using System;
using System.Collections.Generic;
using System.Linq;
using AsyncLua.Values;

namespace AsyncLua.Libraries
{
	/// <summary>
	/// Implements the standard Lua <c>table</c> library with functions for
	/// manipulating arrays and tables.
	/// </summary>
	public sealed class TableLibrary : LuaTableBaseLibrary
	{
		/// <summary>
		/// Gets the namespace name <c>"table"</c>.
		/// </summary>
		public override string Namespace => "table";

		/// <summary>
		/// Populates the table library with functions.
		/// </summary>
		protected override void PopulateTable(LuaState state, LuaTable table)
		{
			table.Set(new LuaValue("insert"), new LuaCallbackFunction(
				(ctx, args) =>
				{
					if (args.Length < 2 || !args[0].TryGetTable(out var tbl))
						return [];

					if (args.Length == 2)
					{
						// table.insert(t, value) — insert at end
						int e = tbl.Length + 1; // first empty element
						tbl.Set(e, args[1]);
					}
					else if (args.Length == 3)
					{
						// table.insert(t, pos, value)
						int e = tbl.Length + 1; // first empty element
						int pos = (int)args[1].AsNumber();

						// Check pos in [1, e]
						if ((ulong)pos - 1u >= (ulong)e)
							throw new LuaRuntimeException("position out of bounds");

						for (int i = e; i > pos; i--)
							tbl.Set(i, tbl.Get(i - 1));
						tbl.Set(pos, args[2]);
					}
					else
					{
						throw new LuaRuntimeException("wrong number of arguments to 'insert'");
					}

					return [];
				}, "table.insert"));

			table.Set(new LuaValue("remove"), new LuaCallbackFunction(
				(ctx, args) =>
				{
					if (args.Length < 1 || !args[0].TryGetTable(out var tbl))
						return [LuaValue.Nil];

					int size = tbl.Length;
					int pos = args.Length > 1 ? (int)args[1].AsNumber() : size;

					// If pos was explicitly given, validate it.
					if (args.Length > 1 && (args.Length < 2 || (ulong)pos - 1u > (ulong)size))
						throw new LuaRuntimeException("position out of bounds");

					// Get the value at pos (may be nil if pos > size).
					var removed = tbl.Get(pos);

					// Shift elements left: t[i] = t[i + 1] for i = pos .. size - 1
					// After the loop, 'i' ends at 'size' (or stays at 'pos' if no shift happened).
					int i = pos;
					for (; i < size; i++)
						tbl.Set(i, tbl.Get(i + 1));
					tbl.Set(i, LuaValue.Nil); // i == max(pos, size)

					return [removed];
				}, "table.remove"));

			table.Set(new LuaValue("concat"), new LuaCallbackFunction(
				(ctx, args) =>
				{
					if (args.Length < 1 || !args[0].TryGetTable(out var tbl))
						return [new LuaValue("")];

					string sep = args.Length > 1 ? args[1].ToString() ?? "" : "";
					int i = args.Length > 2 ? (int)args[2].AsNumber() : 1;
					int last = args.Length > 3 ? (int)args[3].AsNumber() : tbl.Length;

					if (i > last)
						return [new LuaValue("")];

					var parts = new List<string>();
					for (int idx = i; idx < last; idx++)
					{
						AddField(tbl, idx, parts);
						parts.Add(sep);
					}
					if (i <= last)
						AddField(tbl, last, parts);

					return [new LuaValue(string.Concat(parts))];
				}, "table.concat"));

			table.Set(new LuaValue("sort"), new LuaCallbackFunction(
				(ctx, args) =>
				{
					if (args.Length < 1 || !args[0].TryGetTable(out var tbl))
						return [];

					int n = tbl.Length;
					if (n > 1)
					{
						// Build list of values.
						var list = new List<LuaValue>(n);
						for (int i = 1; i <= n; i++)
							list.Add(tbl.Get(i));

						if (args.Length > 1 && args[1].TryGetFunction(out var comparer))
						{
							// Use Lua function as comparator.
							// Lua comparator returns true if a < b.
							list.Sort((a, b) =>
							{
								var result = comparer.Invoke(ctx, new[] { a, b });
								return result.Length > 0 && result[0].ToBoolean() ? -1 : 1;
							});
						}
						else
						{
							// Default sort using Lua < operator.
							list.Sort((a, b) => CompareLuaLess(a, b, ctx));
						}

						// Rebuild the table.
						for (int i = 1; i <= list.Count; i++)
							tbl.Set(i, list[i - 1]);
						for (int i = list.Count + 1; i <= n; i++)
							tbl.Set(i, LuaValue.Nil);
					}

					return [];
				}, "table.sort"));

			table.Set(new LuaValue("pack"), new LuaCallbackFunction(
				(ctx, args) =>
				{
					var t = new LuaTable(args.Length);
					for (int i = 0; i < args.Length; i++)
						t.Set(i + 1, args[i]);
					t.Set(new LuaValue("n"), new LuaValue(args.Length));
					return [t];
				}, "table.pack"));

			table.Set(new LuaValue("unpack"), new LuaCallbackFunction(
				(ctx, args) =>
				{
					if (args.Length < 1 || !args[0].TryGetTable(out var tbl))
						return [];

					int len = tbl.Length;
					int i = args.Length > 1 ? (int)args[1].AsNumber() : 1;
					int e = args.Length > 2 ? (int)args[2].AsNumber() : len;

					if (i > e)
						return [];

					int n = e - i + 1;
					if (n >= int.MaxValue)
						throw new LuaRuntimeException("too many results to unpack");

					var values = new LuaValue[n];
					for (int idx = i; idx <= e; idx++)
						values[idx - i] = tbl.Get(idx);

					return values;
				}, "table.unpack"));

			table.Set(new LuaValue("move"), new LuaCallbackFunction(
				(ctx, args) =>
				{
					if (args.Length < 4 || !args[0].TryGetTable(out var src))
						return [LuaValue.Nil];

					int f = (int)args[1].AsNumber();
					int e = (int)args[2].AsNumber();
					int t = (int)args[3].AsNumber();
					LuaTable dst = args.Length > 4 && args[4].TryGetTable(out var dt) ? dt : src;

					if (e >= f)
					{
						int n = e - f + 1;

						// Check for overflow (like original Lua).
						if (f <= 0 && e > int.MaxValue + f)
							throw new LuaRuntimeException("too many elements to move");
						if (t > int.MaxValue - n + 1)
							throw new LuaRuntimeException("destination wrap around");

						// Determine copy direction to avoid overwriting.
						if (t > e || t <= f || dst != src)
						{
							for (int i = 0; i < n; i++)
								dst.Set(t + i, src.Get(f + i));
						}
						else
						{
							for (int i = n - 1; i >= 0; i--)
								dst.Set(t + i, src.Get(f + i));
						}
					}

					return [dst];
				}, "table.move"));

			table.Set(new LuaValue("create"), new LuaCallbackFunction(
				(ctx, args) =>
				{
					if (args.Length < 1)
						throw new LuaRuntimeException("create: expected at least 1 argument, got 0");

					double sizeseqVal = args[0].AsNumber();
					double sizerestVal = args.Length > 1 ? args[1].AsNumber() : 0;

					if (sizeseqVal < 0 || sizerestVal < 0 || sizeseqVal > int.MaxValue || sizerestVal > int.MaxValue)
						throw new LuaRuntimeException("size out of range");

					int sizeseq = (int)sizeseqVal;
					int sizerest = (int)sizerestVal;

					var t = new LuaTable(sizeseq + sizerest);
					return [t];
				}, "table.create"));
		}

		/// <summary>
		/// Adds a field value to the parts list for <c>table.concat</c>.
		/// Throws an error if the value is not a string or number (like original Lua).
		/// </summary>
		private static void AddField(LuaTable tbl, int index, List<string> parts)
		{
			var v = tbl.Get(index);
			if (v.IsNil)
				throw new LuaRuntimeException($"invalid value (nil) at index {index} in table for 'concat'");

			if (v.TryGetString(out var s))
			{
				parts.Add(s);
			}
			else if (v.Type == LuaType.Number)
			{
				parts.Add(v.ToString());
			}
			else
			{
				throw new LuaRuntimeException($"invalid value ({v.TypeName}) at index {index} in table for 'concat'");
			}
		}

		/// <summary>
		/// Compares two Lua values using the Lua <c>&lt;</c> operator semantics.
		/// Returns -1 if a &lt; b, 0 if equal, 1 if a &gt; b.
		/// </summary>
		private static int CompareLuaLess(LuaValue a, LuaValue b, LuaCallingContext ctx)
		{
			if (a.TryGetNumber(out var na) && b.TryGetNumber(out var nb))
				return na < nb ? -1 : (na > nb ? 1 : 0);

			if (a.TryGetString(out var sa) && b.TryGetString(out var sb))
				return string.Compare(sa, sb, StringComparison.Ordinal);

			if (a.Type == LuaType.Number && b.Type == LuaType.String)
				return -1; // numbers before strings (Lua convention: number < string)

			if (a.Type == LuaType.String && b.Type == LuaType.Number)
				return 1;

			// Fallback: compare by type name as string.
			return string.Compare(a.TypeName, b.TypeName, StringComparison.Ordinal);
		}
	}
}
