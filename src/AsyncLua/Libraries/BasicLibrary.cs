using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using AsyncLua.Parsing.Statements;
using AsyncLua.Values;
using AsyncLua.Compiling;
using AsyncLua.Interpreting;


namespace AsyncLua.Libraries
{
	/// <summary>
	/// Implements the standard Lua global functions: <c>print</c>, <c>type</c>,
	/// <c>tostring</c>, <c>tonumber</c>, <c>error</c>, <c>assert</c>, <c>ipairs</c>,
	/// <c>pairs</c>, <c>next</c>, <c>select</c>, <c>warn</c>, <c>getmetatable</c>,
	/// <c>setmetatable</c>, <c>rawequal</c>, <c>rawlen</c>, <c>rawget</c>, <c>rawset</c>,
	/// <c>pcall</c>, <c>xpcall</c>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Global helper functions added by AsyncLua: <c>is_async</c>, <c>pcall_async</c>,
	/// <c>xpcall_async</c>.
	/// </para>
	/// <para>
	/// The <c>delay</c> and <c>run</c> functions are now part of the <c>task</c> library.
	/// </para>
	/// </remarks>
	public sealed class BasicLibrary : LuaGlobalBaseLibrary
	{
		protected override void PopulateTable(LuaState state, LuaTable table)
		{
			state.SetGlobal("print", new LuaCallbackFunction(Print, "print"));
			state.SetGlobal("warn", new LuaCallbackFunction(Warn, "warn"));
			state.SetGlobal("error", new LuaCallbackFunction(Error, "error"));
			state.SetGlobal("type", new LuaCallbackFunction(Type, "type"));
			state.SetGlobal("tostring", new LuaCallbackFunction(ToString, "tostring", isAsync: false));
			state.SetGlobal("tonumber", new LuaCallbackFunction(ToNumber, "tonumber", isAsync: false));
			state.SetGlobal("is_async", new LuaCallbackFunction(IsAsync, "is_async"));
			state.SetGlobal("assert", new LuaCallbackFunction(Assert, "assert"));
			state.SetGlobal("pcall", new LuaCallbackFunction(Pcall, "pcall", isAsync: false));
			state.SetGlobal("pcall_async", new LuaCallbackFunction(Pcall, "pcall_async", isAsync: true));
			state.SetGlobal("xpcall", new LuaCallbackFunction(Xpcall, "xpcall", isAsync: false));
			state.SetGlobal("xpcall_async", new LuaCallbackFunction(Xpcall, "xpcall_async", isAsync: true));
			state.SetGlobal("ipairs", new LuaCallbackFunction(Ipairs, "ipairs"));
			state.SetGlobal("pairs", new LuaCallbackFunction(Pairs, "pairs"));
			state.SetGlobal("next", new LuaCallbackFunction(Next, "next"));
			state.SetGlobal("select", new LuaCallbackFunction(Select, "select"));
			state.SetGlobal("getmetatable", new LuaCallbackFunction(GetMetatable, "getmetatable"));
			state.SetGlobal("setmetatable", new LuaCallbackFunction(SetMetatable, "setmetatable"));
			state.SetGlobal("rawequal", new LuaCallbackFunction(RawEqual, "rawequal"));
			state.SetGlobal("rawlen", new LuaCallbackFunction(RawLen, "rawlen"));
			state.SetGlobal("rawget", new LuaCallbackFunction(RawGet, "rawget"));
			state.SetGlobal("rawset", new LuaCallbackFunction(RawSet, "rawset"));
			state.SetGlobal("load", new LuaCallbackFunction(Load, "load"));
			state.SetGlobal("dostring", new LuaCallbackFunction(DoString, "dostring"));
			state.SetGlobal("setfenv", new LuaCallbackFunction(SetFenv, "setfenv"));
			state.SetGlobal("getfenv", new LuaCallbackFunction(GetFenv, "getfenv"));

			// Set _VERSION global constant.
			var version = typeof(BasicLibrary).Assembly.GetName().Version!.ToString();
			state.SetGlobal("_VERSION", new LuaValue($"AsyncLua {version}"));
		}

		private static LuaValue[] Print(LuaCallingContext ctx, LuaValue[] args)
		{
			if (ctx.Print is null)
				return [];
			var parts = new string[args.Length];
			for (int i = 0; i < args.Length; i++)
				parts[i] = args[i].ToString();
			ctx.Print?.Invoke(string.Join("\t", parts));
			return [];
		}

		private static LuaValue[] Warn(LuaCallingContext ctx, LuaValue[] args)
		{
			var target = ctx.Warn ?? ctx.Print;
			if (target is null)
				return [];
			var parts = new string[args.Length];
			for (int i = 0; i < args.Length; i++)
				parts[i] = args[i].ToString();
			target.Invoke(string.Join("\t", parts));
			return [];
		}

		private static LuaValue[] Error(LuaCallingContext ctx, LuaValue[] args)
		{
			var value = args.Length > 0 ? args[0] : LuaValue.Nil;

			// Lua raises the value untouched - a table stays a table - and only a string gets
			// the "position" prefix, and only when the level is above 0. Levels above 1 refer
			// to an outer frame, which this VM does not track, so they behave like 1.
			int level = 1;
			if (args.Length > 1 && args[1].TryToNumber(out var raw) && !double.IsNaN(raw))
				level = (int)raw;

			throw new LuaRuntimeException(value, addPosition: value.Type == LuaType.String && level > 0);
		}

		private static LuaValue[] Type(LuaCallingContext ctx, LuaValue[] args)
		{
			var typeName = args.Length == 0 ? "nil" : args[0].TypeName;
			return [new LuaValue(typeName)];
		}

		private static async Task<LuaValue[]> ToString(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0)
				return [new LuaValue("nil")];

			var value = args[0];

			// Check for __tostring metamethod.
			var mt = value.TryGetObject(out var valueObj) ? valueObj.Metatable : null;
			if (mt != null && mt.TryGetValue(LuaMetatableEvent.ToString, out var handler1))
			{
				if (handler1.TryGetFunction(out var func1))
					return await func1.InvokeAsync(ctx, new[] { value });
			}

			var typeMtToString = ctx.State.TypeMetatables[(int)value.Type];
			if (typeMtToString is not null
				&& typeMtToString.TryGetValue(LuaMetatableEvent.ToString, out var handler2))
			{
				if (handler2.TryGetFunction(out var func2))
					return await func2.InvokeAsync(ctx, new[] { value });
			}

			return [new LuaValue(value.ToString())];
		}

		private static async Task<LuaValue[]> ToNumber(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0)
				throw new LuaRuntimeException("bad argument #1 to 'tonumber' (value expected)");

			// A base turns the call into an integer parse: the text is required there, and a number
			// argument is refused instead of being converted.
			if (args.Length > 1 && !args[1].IsNil)
				return ToNumberInBase(args);

			var value = args[0];

			// A number needs no conversion - it is returned as it came in.
			if (value.Type == LuaType.Number)
				return [value];

			// Check for __tonumber metamethod (individual metatable first).
			var mt = value.TryGetObject(out var valueObj) ? valueObj.Metatable : null;
			if (mt != null && mt.TryGetValue(LuaMetatableEvent.ToNumber, out var handler1))
			{
				if (handler1.TryGetFunction(out var func1))
					return await func1.InvokeAsync(ctx, new[] { value });
			}

			// Then type metatable.
			var typeMtToNumber = ctx.State.TypeMetatables[(int)value.Type];
			if (typeMtToNumber is not null
				&& typeMtToNumber.TryGetValue(LuaMetatableEvent.ToNumber, out var handler2))
			{
				if (handler2.TryGetFunction(out var func2))
					return await func2.InvokeAsync(ctx, new[] { value });
			}

			// Anything that is not a numeral string simply has no conversion: nil is the answer,
			// not an error, exactly as in Lua.
			if (!value.TryGetString(out var text))
				return [LuaValue.Nil];

			return [ParseNumeral(text) ?? LuaValue.Nil];
		}

		/// <summary>
		/// Implements <c>tonumber(text, base)</c>: digits are read in the given base, a sign and
		/// surrounding spaces are allowed, and any other character fails the whole conversion.
		/// </summary>
		private static LuaValue[] ToNumberInBase(LuaValue[] args)
		{
			if (!args[0].TryGetString(out var text))
				throw new LuaRuntimeException("bad argument #1 to 'tonumber' (string expected, got " + args[0].TypeName + ")");

			if (!args[1].TryToNumber(out var rawBase) || rawBase != Math.Truncate(rawBase) || double.IsInfinity(rawBase))
				throw new LuaRuntimeException("bad argument #2 to 'tonumber' (number has no integer representation)");

			if (rawBase < 2 || rawBase > 36)
				throw new LuaRuntimeException("bad argument #2 to 'tonumber' (base out of range)");

			return [ParseInBase(text, (int)rawBase) ?? LuaValue.Nil];
		}

		/// <summary>
		/// Converts a numeral the way Lua does: decimal with an optional fraction and exponent, or
		/// a hexadecimal integer, with the sign and surrounding spaces allowed.
		/// </summary>
		/// <returns>The number, or <see langword="null"/> when the text is not exactly one numeral.</returns>
		private static LuaValue? ParseNumeral(string text)
		{
			var digits = text.Trim();
			if (digits.Length == 0)
				return null;

			// Lua refuses "inf" and "nan" outright; without this check double.TryParse would accept
			// .NET's spellings of both.
			if (digits.IndexOf('n') >= 0 || digits.IndexOf('N') >= 0)
				return null;

			bool negative = false;
			int start = 0;
			if (digits[0] == '+' || digits[0] == '-')
			{
				negative = digits[0] == '-';
				start = 1;
			}

			// Hexadecimal numerals are read by hand: NumberStyles does not cover a 0x prefix,
			// and hexadecimal floats (0x1p4) are a documented lexer gap rather than a tonumber one.
			if (start + 1 < digits.Length && digits[start] == '0' &&
				(digits[start + 1] == 'x' || digits[start + 1] == 'X'))
			{
				double hexadecimal = 0;
				int hexadecimalDigits = 0;
				for (int i = start + 2; i < digits.Length; i++)
				{
					int digit = DigitValue(digits[i]);
					if (digit < 0 || digit >= 16)
						return null;
					hexadecimal = hexadecimal * 16 + digit;
					hexadecimalDigits++;
				}

				if (hexadecimalDigits == 0)
					return null;

				return new LuaValue(negative ? -hexadecimal : hexadecimal);
			}

			if (!double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
				return null;

			return new LuaValue(value);
		}

		/// <summary>
		/// Converts a signed sequence of digits in the given base, failing on the first character
		/// that is not a digit of that base.
		/// </summary>
		/// <returns>The number, or <see langword="null"/> when the text is not a clean digit sequence.</returns>
		private static LuaValue? ParseInBase(string text, int numberBase)
		{
			var digits = text.Trim();
			if (digits.Length == 0)
				return null;

			bool negative = false;
			int start = 0;
			if (digits[0] == '+' || digits[0] == '-')
			{
				negative = digits[0] == '-';
				start = 1;
			}

			if (start >= digits.Length)
				return null;

			double value = 0;
			for (int i = start; i < digits.Length; i++)
			{
				int digit = DigitValue(digits[i]);
				if (digit < 0 || digit >= numberBase)
					return null;
				value = value * numberBase + digit;
			}

			return new LuaValue(negative ? -value : value);
		}

		/// <summary>
		/// Returns the value of a digit character in any base up to 36, or -1 when the character
		/// is not a digit at all.
		/// </summary>
		private static int DigitValue(char character)
		{
			if (character >= '0' && character <= '9')
				return character - '0';
			if (character >= 'a' && character <= 'z')
				return character - 'a' + 10;
			if (character >= 'A' && character <= 'Z')
				return character - 'A' + 10;
			return -1;
		}

		private static LuaValue[] IsAsync(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0 || !args[0].TryGetFunction(out var func))
				return [LuaValue.Nil];
			return [LuaValue.FromBoolean(func.IsAsync)];
		}

		private static LuaValue[] Assert(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0)
				throw new LuaRuntimeException("bad argument #1 to 'assert' (value expected)");

			if (args[0].ToBoolean())
				return args;

			// Like Lua, a falsy assert raises its second argument as-is, defaulting to the
			// "assertion failed!" string; a string message also gets the position.
			var message = args.Length > 1 ? args[1] : new LuaValue("assertion failed!");
			throw new LuaRuntimeException(message, addPosition: message.Type == LuaType.String);
		}

		private static async Task<LuaValue[]> Pcall(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0 || !args[0].TryGetFunction(out var func))
				throw new LuaRuntimeException("pcall: expected function as first argument, got " + (args.Length > 0 ? args[0].TypeName : "nil"));

			try
			{
				var result = await func.InvokeAsync(ctx, args.Skip(1).ToArray());
				return result.Prepend(LuaValue.True).ToArray();
			}
			catch (LuaRuntimeException ex)
			{
				// Lua hands pcall the positioned form of a string error; other values stay as raised.
				return [LuaValue.False, ex.ErrorValueWithPosition];
			}
			catch (OperationCanceledException)
			{
				// Cancellation is the host's decision, not a Lua error to be swallowed.
				throw;
			}
			catch (Exception ex)
			{
				// A .NET exception escaping a library or a host binding is a runtime error from
				// Lua's point of view: report it as `false, message` instead of tearing the
				// script down through a try/catch that cannot see it.
				return [LuaValue.False, new LuaValue(ex.Message)];
			}
		}

		private static async Task<LuaValue[]> Xpcall(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0 || !args[0].TryGetFunction(out var func))
				throw new LuaRuntimeException("pcall: expected function as first argument, got " + (args.Length > 0 ? args[0].TypeName : "nil"));
			if (args.Length == 1 || !args[1].TryGetFunction(out var errHandlerFunc))
				throw new LuaRuntimeException("pcall: expected error handler function as second argument, got " + (args.Length > 1 ? args[1].TypeName : "nil"));

			try
			{
				var result = await func.InvokeAsync(ctx, args.Skip(2).ToArray());
				return result.Prepend(LuaValue.True).ToArray();
			}
			catch (LuaRuntimeException ex)
			{
				var errHandlerResult = await errHandlerFunc.InvokeAsync(ctx, ex.ErrorValueWithPosition);
				return errHandlerResult.Prepend(LuaValue.False).ToArray();
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (Exception ex)
			{
				var errHandlerResult = await errHandlerFunc.InvokeAsync(ctx, new LuaValue(ex.Message));
				return errHandlerResult.Prepend(LuaValue.False).ToArray();
			}
		}

		private static LuaValue[] Ipairs(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0 || !args[0].TryGetTable(out var t))
				return [LuaValue.Nil];

			var iter = new LuaCallbackFunction(
				(ctx2, args2) =>
				{
					var tbl = args2[0].AsTable();
					var idx = (int)args2[1].AsNumber() + 1;
					var val = tbl.Get(idx);
					if (val.IsNil)
						return [];
					return [new LuaValue(idx), val];
				}, "ipairs_iter");

			return [iter, t, LuaValue.FromNumber(0)];
		}

		private static LuaValue[] Pairs(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0)
				return [LuaValue.Nil];

			var target = args[0];

			// Check for __pairs metamethod (Lua 5.2+ semantics).
			var mt = target.TryGetObject(out var targetObj) ? targetObj.Metatable : null;
			if (mt != null && mt.ContainsKey(LuaMetatableEvent.Pairs))
			{
				var handler = mt.Get(LuaMetatableEvent.Pairs);
				if (handler.TryGetFunction(out var func1))
					return func1.Invoke(ctx, new[] { target });
			}

			// Type metatables (per-type shared metatables).
			var typeMt = ctx.State.TypeMetatables[(int)target.Type];
			if (mt == null && typeMt is not null
				&& typeMt.ContainsKey(LuaMetatableEvent.Pairs))
			{
				var handler = typeMt.Get(LuaMetatableEvent.Pairs);
				if (handler.TryGetFunction(out var func2))
					return func2.Invoke(ctx, new[] { target });
			}

			if (!target.TryGetTable(out var t))
				return [LuaValue.Nil];

			return [ctx.State.GetGlobal("next"),
				t,
				LuaValue.Nil];
		}

		private static LuaValue[] Next(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0 || !args[0].TryGetTable(out var tbl))
				return [LuaValue.Nil];

			var key = args.Length > 1 ? args[1] : LuaValue.Nil;

			// The table owns the traversal order (array part 1..n, then the hash part in insertion
			// order) and the positions, so a step is a position lookup instead of a full rescan.
			return tbl.TryGetNext(key, out var nextKey, out var nextValue)
				? [nextKey, nextValue]
				: [LuaValue.Nil];
		}

		private static LuaValue[] Select(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0)
				return [];

			if (args.Length > 0 && args[0].TryGetString(out var str) && str == "#")
			{
				return [new LuaValue(args.Length - 1)];
			}

			var index = (int)args[0].AsNumber();
			int startIndex = index >= 0 ? index : args.Length + index;
			if (startIndex < 1)
				startIndex = 1;
			if (startIndex > args.Length)
				startIndex = args.Length;

			int count = args.Length - startIndex;
			var values = new LuaValue[count];
			for (int i = 0; i < count; i++)
				values[i] = args[startIndex + i];

			return values;
		}

		private static LuaValue[] GetMetatable(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0)
				return [LuaValue.Nil];

			var mt = args[0].TryGetObject(out var obj) ? obj.Metatable : null;
			if (mt is null)
				return [LuaValue.Nil];

			// Check for __metatable field.
			if (mt.ContainsKey(LuaMetatableEvent.MetaTable))
			{
				var protectedMt = mt.Get(LuaMetatableEvent.MetaTable);
				return [protectedMt];
			}

			return [mt];
		}

		private static LuaValue[] SetMetatable(LuaCallingContext ctx, LuaValue[] args)
		{
			// A metatable carrying __metatable is locked against replacement, whatever the
			// value is - checking this first keeps the diagnostic about the lock rather than
			// about the type of a userdata whose metatable the host owns.
			if (args.Length >= 1 && args[0].TryGetObject(out var lockOwner) && lockOwner.Metatable is { } current && current.ContainsKey(LuaMetatableEvent.MetaTable))
				throw new LuaRuntimeException("cannot change a protected metatable");

			// Lua only lets a table carry an individual metatable, so a fresh table is the
			// normal case rather than an error: a table without a metatable is exactly what
			// this function is asked to give one to.
			if (args.Length < 1 || !args[0].TryGetTable(out var obj))
				throw new LuaRuntimeException("bad argument #1 to 'setmetatable' (table expected, got " +
					(args.Length == 0 ? "no value" : args[0].TypeName) + ")");

			if (args.Length < 2)
				throw new LuaRuntimeException("bad argument #2 to 'setmetatable' (nil or table expected, got no value)");

			if (args[1].IsNil)
			{
				obj.Metatable = null;
				return [obj];
			}

			if (!args[1].TryGetTable(out var mtTable))
				throw new LuaRuntimeException("bad argument #2 to 'setmetatable' (nil or table expected, got " + args[1].TypeName + ")");

			obj.Metatable = mtTable;
			return [obj];
		}

		private static LuaValue[] RawEqual(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length < 2)
				return [LuaValue.False];

			return [LuaValue.FromBoolean(args[0].Equals(args[1]))];
		}

		private static LuaValue[] RawLen(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0)
				throw new LuaRuntimeException("rawlen: expected 1 argument, got 0");

			var value = args[0];

			if (value.TryGetTable(out var tbl))
				return [new LuaValue(tbl.Length)];

			if (value.TryGetString(out var str))
				return [new LuaValue(str.Length)];

			throw new LuaRuntimeException("rawlen: expected a table or string, got " + value.TypeName);
		}

		private static LuaValue[] RawGet(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length < 2 || !args[0].TryGetTable(out var tbl))
				throw new LuaRuntimeException("rawget: expected a table as first argument");

			return [tbl.Get(args[1])];
		}

		private static LuaValue[] Load(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0)
				return [LuaValue.Nil, new LuaValue(
					"bad argument #1 to 'load' (string or function expected, got no value)")];

			string chunk;
			if (args[0].TryGetString(out var str))
			{
				chunk = str;
			}
			else if (args[0].TryGetFunction(out var readerFunc))
			{
				// Read chunks from the function until it returns nil.
				var sb = new System.Text.StringBuilder();
				while (true)
				{
					var chunkResult = readerFunc.Invoke(ctx);
					if (chunkResult.Length == 0 || chunkResult[0].IsNil)
						break;
					sb.Append(chunkResult[0].ToString());
				}
				chunk = sb.ToString();
			}
			else
			{
				return [LuaValue.Nil, new LuaValue(
					"bad argument #1 to 'load' (string or function expected, got " + args[0].TypeName + ")")];
			}

			// Optional arguments.
			string sourceName = args.Length > 1 ? args[1].ToString() : "=(load)";
			string mode = args.Length > 2 ? args[2].ToString() ?? "bt" : "bt";
			LuaTable? env = args.Length > 3 && args[3].TryGetTable(out var envTable) ? envTable : null;

			bool allowBinary = mode.Contains('b');
			bool allowText = mode.Contains('t');

			try
			{
				// Try binary first if allowed and the data looks like bytecode.
				if (allowBinary && chunk.Length >= 4 &&
					chunk[0] == '\x1b' && chunk[1] == 'A' && chunk[2] == 's' && chunk[3] == 'L')
				{
					byte[] data = System.Text.Encoding.GetEncoding("ISO-8859-1").GetBytes(chunk);
				var prototype = PrototypeSerializer.Deserialize(data);
					var state = ctx.State;

					// Create fresh upvalues (nil) for any upvalue descriptions in the prototype.
					var upvalues = prototype.UpvalueDescriptions.Length > 0
						? Array.ConvertAll(prototype.UpvalueDescriptions, _ => Upvalue.CreateClosed(LuaValue.Nil))
						: Array.Empty<Upvalue>();

					var func = new LuaNativeFunction(prototype, upvalues: upvalues, environment: env);

					return [func];
				}

				if (!allowText)
					return [LuaValue.Nil, new LuaValue(
						"attempt to load a text chunk (mode is 'b')")];

				// Parse and compile as Lua source code.
				var state2 = ctx.State;
				var block = state2.Parser.Parse(chunk);
				var textProto = AsyncLuaCompiler.Compile(block, state2.CompilerSettings, sourceName: sourceName);
				var func2 = new LuaNativeFunction(textProto, environment: env);

				if (env is not null)
					func2.Environment = env;

				return [func2];
			}
			catch (Exception ex)
			{
				return [LuaValue.Nil, new LuaValue(ex.Message)];
			}
		}

		private static LuaValue[] DoString(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0)
				throw new LuaRuntimeException("bad argument #1 to 'dostring' (string expected, got no value)");

			if (!args[0].TryGetString(out var codeStr))
				throw new LuaRuntimeException("bad argument #1 to 'dostring' (string expected, got " + args[0].TypeName + ")");

			string code = codeStr;
			var state = ctx.State;

			try
			{
				var block = state.Parser.Parse(code);
				var prototype = AsyncLuaCompiler.Compile(block, state.CompilerSettings, sourceName: "=(dostring)");
				return AsyncLuaInterpreter.Call(prototype, ctx);
			}
			catch (Exception ex)
			{
				throw new LuaRuntimeException($"dostring: {ex.Message}");
			}
		}

		private static LuaValue[] SetFenv(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length < 2)
				throw new LuaRuntimeException("bad argument #1 to 'setfenv' (function or number expected, got no value)");

			if (!args[1].TryGetTable(out var envTable))
				throw new LuaRuntimeException("bad argument #2 to 'setfenv' (table expected, got " + args[1].TypeName + ")");

			if (args[0].TryGetNumber(out var level))
			{
				int stackLevel = (int)level;
				if (stackLevel == 0)
				{
					ctx.Globals = envTable;
					return [LuaValue.True];
				}
				// Stack levels > 0 are not currently supported.
				throw new LuaRuntimeException("setfenv: stack levels above 0 are not supported");
			}
			else if (args[0].TryGetFunction(out var targetFunc) && targetFunc is LuaNativeFunction nativeFunc)
			{
				nativeFunc.Environment = envTable;
				return [LuaValue.True];
			}
			else if (args[0].TryGetFunction(out var callbackFunc) && callbackFunc is LuaCallbackFunction)
			{
				throw new LuaRuntimeException("setfenv: cannot change environment of a C function");
			}
			else
			{
				throw new LuaRuntimeException("bad argument #1 to 'setfenv' (function or number expected, got " + args[0].TypeName + ")");
			}
		}

		private static LuaValue[] GetFenv(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0)
			{
				// getfenv() defaults to level 1 (calling function) — return current context globals.
				return [ctx.Globals];
			}

			if (args[0].TryGetNumber(out var level))
			{
				int stackLevel = (int)level;
				if (stackLevel == 0)
				{
					return [ctx.Globals];
				}
				// Stack levels > 0 are not currently supported.
				throw new LuaRuntimeException("getfenv: stack levels above 0 are not supported");
			}
			else if (args[0].TryGetFunction(out var targetFunc) && targetFunc is LuaNativeFunction nativeFunc)
			{
				return [nativeFunc.Environment ?? ctx.Globals];
			}
			else if (args[0].TryGetFunction(out var callbackFunc) && callbackFunc is LuaCallbackFunction)
			{
				return [ctx.Globals];
			}
			else
			{
				throw new LuaRuntimeException("bad argument #1 to 'getfenv' (function or number expected, got " + args[0].TypeName + ")");
			}
		}


		private static LuaValue[] RawSet(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length < 3 || !args[0].TryGetTable(out var tbl))
				throw new LuaRuntimeException("rawset: expected a table as first argument");

			tbl.Set(args[1], args[2]);
			return [tbl];
		}
	}
}
