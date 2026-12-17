using System.Collections.Generic;
using System.Linq;

namespace AsyncLua.Values
{
	public static class LuaValueExtensions
	{
		/// <summary>
		/// Creates a shallow copy of the given Lua table.
		/// </summary>
		/// <param name="table">The Lua table to clone.</param>
		/// <returns>A shallow copy of the given Lua table.</returns>
		public static LuaTable ShallowClone(this LuaTable table)
		{
			var result = new LuaTable
			{
				Metatable = table.Metatable
			};
			foreach (var kvp in table)
				result.Set(kvp.Key, kvp.Value);
			return result;
		}

		/// <summary>
		/// Creates a deep copy of the given Lua table.
		/// </summary>
		/// <param name="table">The Lua table to clone.</param>
		/// <returns>A deep copy of the given Lua table.</returns>
		public static LuaTable DeepClone(this LuaTable table)
		{
			return DeepClone(table, []);
		}

		/// <summary>
		/// Creates a deep copy of the given Lua table.
		/// </summary>
		/// <param name="table">The Lua table to clone.</param>
		/// <param name="visited">A dictionary to keep track of visited tables to avoid infinite recursion.</param>
		/// <returns>A deep copy of the given Lua table.</returns>
		public static LuaTable DeepClone(this LuaTable table, Dictionary<LuaValue, LuaValue>? visited)
		{
			if (visited is not null && visited.TryGetValue(table, out var clone))
				return clone.AsTable();
			var result = new LuaTable();
			if (visited is not null)
				visited[table] = result;
			result.Metatable = table.Metatable?.DeepClone(visited);
			foreach (var kvp in table)
				result.Set(kvp.Key, kvp.Value.DeepClone(visited));
			return result;
		}

		/// <summary>
		/// Creates a deep copy of the given Lua value (even tables and metatables).
		/// </summary>
		/// <param name="value">The Lua value to clone.</param>
		/// <returns>A deep copy of the given Lua value.</returns>
		public static LuaValue DeepClone(this LuaValue value)
		{
			return DeepClone(value, []);
		}

		/// <summary>
		/// Creates a deep copy of the given Lua value (even tables and metatables).
		/// </summary>
		/// <param name="value">The Lua value to clone.</param>
		/// <param name="visited">A dictionary to keep track of visited values to avoid infinite recursion.
		/// Pass null to disable tracking of visited values.</param>
		/// <returns>A deep copy of the given Lua value.</returns>
		public static LuaValue DeepClone(this LuaValue value, Dictionary<LuaValue, LuaValue>? visited)
		{
			if (visited is not null && visited.TryGetValue(value, out var clone))
				return clone;

			switch (value.Type)
			{
				// Literal types (nil, boolean, number and string) carry no mutable state.
				case LuaType.Nil:
				case LuaType.Boolean:
				case LuaType.Number:
				case LuaType.String:
					return value;
				case LuaType.Table:
					value.TryGetTable(out var table);
					return table.DeepClone(visited);
				case LuaType.UserData:
					value.TryGetUserData(out var userData);
					var userDataClone = new LuaUserData(userData.Target, userData.UserDataTypeName);
					if (visited is not null)
						visited[value] = userDataClone;
					userDataClone.Metatable = userData.Metatable?.DeepClone(visited);
					return userDataClone;
				// Pass-through Task and Thread, they are complex to clone and not very useful in most cases
				default:
					return value;
			}
		}

		/// <summary>
		/// Resolves a namespace within the given Lua table. If the namespace does not exist, it will be created.
		/// </summary>
		/// <param name="table">The Lua table to resolve the namespace within. Typically this is global table.</param>
		/// <param name="namespaceStr">The namespace to resolve. Can contain dots to denote sub-namespaces (e.g. "math.utils"). If null or empty, the global table is returned.</param>
		/// <returns></returns>
		public static LuaTable ResolveNamespace(this LuaTable table, string? namespaceStr)
		{
			if (string.IsNullOrEmpty(namespaceStr))
				return table;

			var parts = namespaceStr!.Split('.');
			for (int i = 0; i < parts.Length; i++)
			{
				var part = parts[i];
				var partStr = new LuaValue(part);
				if (table.TryGetValue(partStr, out var value) && value.TryGetTable(out var next))
				{
					table = next;
				}
				else
				{
					next = new LuaTable();
					table[partStr] = next;
					table = next;
				}
			}

			return table;
		}

		/// <summary>
		/// Creates a deep clone of this table merged with another table (non-mutating).
		/// The original tables are not modified - a new table is always returned.
		/// For keys that exist in both tables:
		///   1) If both values are tables, they are merged recursively into a new table.
		///   2) Otherwise, the value from <paramref name="otherTable"/> is used.
		/// For keys only in <paramref name="otherTable"/>, they are added.
		/// Keys only in <paramref name="table"/> are preserved (deep-cloned).
		/// All nested tables are deep-cloned to avoid reference sharing.
		/// </summary>
		/// <param name="table">The source table (not modified).</param>
		/// <param name="otherTable">The table to merge in (not modified).</param>
		/// <returns>A new table that is the merged result of both input tables.</returns>
		public static LuaTable DeepMergeWith(this LuaTable table, LuaTable otherTable)
		{
			return DeepMergeWith(table, otherTable, []);
		}

		/// <summary>
		/// Creates a deep clone of this table merged with another table (non-mutating).
		/// The original tables are not modified - a new table is always returned.
		/// For keys that exist in both tables:
		///   1) If both values are tables, they are merged recursively into a new table.
		///   2) Otherwise, the value from <paramref name="otherTable"/> is used.
		/// For keys only in <paramref name="otherTable"/>, they are added.
		/// Keys only in <paramref name="table"/> are preserved (deep-cloned).
		/// All nested tables are deep-cloned to avoid reference sharing.
		/// </summary>
		/// <param name="table">The source table (not modified).</param>
		/// <param name="otherTable">The table to merge in (not modified).</param>
		/// <param name="visited">A dictionary to keep track of visited tables to avoid infinite recursion.</param>
		/// <returns>A new table that is the merged result of both input tables.</returns>
		public static LuaTable DeepMergeWith(this LuaTable table, LuaTable otherTable, Dictionary<LuaValue, LuaValue>? visited)
		{
			if (table == null)
				return otherTable;
			if (otherTable == null)
				return table;

			var result = DeepClone(table, visited);
			foreach (var kvp in otherTable.Entries)
			{
				var existingValue = result.Get(kvp.Key);

				if (existingValue.TryGetTable(out var existingTable) && kvp.Value.TryGetTable(out var newValueTable))
				{
					result.Set(kvp.Key, existingTable.DeepMergeWith(newValueTable, visited));
				}
				else
				{
					result.Set(kvp.Key, kvp.Value.DeepClone(visited));
				}
			}

			return result;
		}

		/// <summary>
		/// Creates a snapshot of the current Lua state, including all global variables and tables.
		/// Useful for concurrent execution.
		/// </summary>
		/// <returns>A new Lua script that is a snapshot of the original.</returns>
		public static LuaState CreateSnapshot(this LuaState state)
		{
			var snapshotLua = new LuaState(state.Globals, state.Parser,
				state.CompilerSettings.Clone(), state.InterpreterSettings.Clone());

			for (int i = 0; i < state.TypeMetatables.Length; i++)
			{
				var metatable = state.TypeMetatables[i];
				if (metatable is not null)
					snapshotLua.TypeMetatables[i] = metatable.DeepClone();
			}

			return snapshotLua;
		}
	}
}
