using AsyncLua.Compiling;
using AsyncLua.Interpreting;
using AsyncLua.Parsing;
using AsyncLua.Values;

namespace AsyncLua.Tests.Integration;

/// <summary>
/// Tests for metatable support.
/// </summary>
public class MetatableInterpreterTests
{
	/// <summary>
	/// Creates a LuaState with standard library helpers (setmetatable, getmetatable, type, rawget, rawset).
	/// </summary>
	private static LuaState CreateState()
	{
		var state = new LuaState();

		// setmetatable(value, mt) → value
		state.SetGlobal("setmetatable", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length < 1)
					return [new LuaValue("setmetatable: expected at least 1 argument")];
				var target = args[0];
				if (args.Length < 2 || args[1].Type == LuaType.Nil)
					target.AsObject().Metatable = null;
				else if (args[1].Type == LuaType.Table)
					target.AsObject().Metatable = args[1].AsTable();
				return [target];
			}, "setmetatable"));

		// getmetatable(value) → metatable as table, or nil
		state.SetGlobal("getmetatable", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length == 0)
					return [LuaValue.Nil];
				var mt = args[0].Type is LuaType.Table or LuaType.Function or LuaType.UserData or LuaType.Thread ? args[0].AsObject().Metatable : null;
				if (mt == null)
					return [LuaValue.Nil];
				return [mt];
			}, "getmetatable"));

		// type(value) → string
		state.SetGlobal("type", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length == 0)
					return [new LuaValue("nil")];
				return [new LuaValue(args[0].TypeName)];
			}, "type"));

		// tostring(value) → string
		state.SetGlobal("tostring", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length == 0)
					return [new LuaValue("nil")];
				return [new LuaValue(args[0].ToString())];
			}, "tostring"));

		// rawget(table, key) → value
		state.SetGlobal("rawget", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length < 2 || args[0].Type != LuaType.Table)
					return [LuaValue.Nil];
				var table = args[0].AsTable();
				return [table.Get(args[1])];
			}, "rawget"));

		// rawset(table, key, value) → table
		state.SetGlobal("rawset", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length < 3 || args[0].Type != LuaType.Table)
					return [LuaValue.Nil];
				var table = args[0].AsTable();
				table.Set(args[1], args[2]);
				return [table];
			}, "rawset"));

		// Helper: make_metatable(table) — sets a C#-backed __len that always returns 42
		state.SetGlobal("make_callback_mt", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length < 1 || args[0].Type != LuaType.Table)
					return [LuaValue.Nil];
				var target = args[0].AsTable();
				var mt = new LuaTable();
				mt.Set(LuaMetatableEvent.Len, new LuaCallbackFunction(
					(ctx2, args2) => [new LuaValue(42)], "cb_len"));
				target.Metatable = mt;
				return [target];
			}, "make_callback_mt"));

		return state;
	}


	private static LuaCallingContext CreateContext()
	{
		var state = CreateState();
		return state.CreateContext();
	}

	private static LuaValue[] CompileAndExecute(string code)
	{
		var parser = new AsyncLuaParser();
		var block = parser.Parse(code);
		var prototype = AsyncLuaCompiler.Compile(block, sourceName: "test");
		var context = CreateContext();
		return AsyncLuaInterpreter.Call(prototype, context);
	}

	// ═══════════════════════════════════════════════════════════════
	// Default mode tests (standard Lua behaviour)
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void Default_Add_MetatableOnTable()
	{
		// __add on tables should work in Default mode.
		var result = CompileAndExecute(@"
			local t1 = { value = 10 }
			local t2 = { value = 20 }
			local mt = {
				__add = function(a, b)
					return { value = a.value + b.value }
				end
			}
			setmetatable(t1, mt)
			setmetatable(t2, mt)
			local t3 = t1 + t2
			return t3.value
		");
		Assert.Equal(30.0, result.FirstValue().Number());
	}

	[Fact]
	public void Default_Add_NumberWithoutMetatable_Works()
	{
		// Standard Lua: numbers have intrinsic arithmetic, no metatable needed.
		var result = CompileAndExecute("return 10 + 20");
		Assert.Equal(30.0, result.FirstValue().Number());
	}

	[Fact]
	public void Default_Index_MetatableOnTable()
	{
		// __index on tables for missing keys.
		var result = CompileAndExecute(@"
			local t = {}
			local mt = {
				__index = function(tbl, key)
					return 'fallback:' .. key
				end
			}
			setmetatable(t, mt)
			return t.missing_key
		");
		Assert.Equal("fallback:missing_key", result.FirstValue().Str());
	}

	[Fact]
	public void Default_Index_MetatableTable()
	{
		// __index as a table.
		var result = CompileAndExecute(@"
			local t = {}
			local fallback = { x = 42, y = 99 }
			local mt = { __index = fallback }
			setmetatable(t, mt)
			return t.x, t.y, t.z
		");
		Assert.Equal(42.0, result[0].Number());
		Assert.Equal(99.0, result[1].Number());
		Assert.Equal(LuaValue.Nil, result[2]);
	}

	[Fact]
	public void Default_NewIndex_MetatableOnTable()
	{
		// __newindex for new keys.
		var result = CompileAndExecute(@"
			local t = {}
			local stored = {}
			local mt = {
				__newindex = function(tbl, key, value)
					stored[key] = value
				end
			}
			setmetatable(t, mt)
			t.new_key = 'hello'
			return rawget(t, 'new_key'), stored.new_key
		");
		Assert.Equal(LuaValue.Nil, result[0]); // not stored in original table
		Assert.Equal("hello", result[1].Str()); // stored in fallback
	}

	[Fact]
	public void Default_NewIndex_ExistingKey_DoesNotTrigger()
	{
		// __newindex should NOT be called for existing keys in Default mode.
		var result = CompileAndExecute(@"
			local t = { existing = 1 }
			local mt = {
				__newindex = function(tbl, key, value)
					error('should not be called')
				end
			}
			setmetatable(t, mt)
			t.existing = 42
			return t.existing
		");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public void Default_Call_MetatableOnTable()
	{
		// __call on table.
		var result = CompileAndExecute(@"
			local t = {}
			local mt = {
				__call = function(tbl, a, b)
					return a + b
				end
			}
			setmetatable(t, mt)
			return t(10, 20)
		");
		Assert.Equal(30.0, result.FirstValue().Number());
	}

	[Fact]
	public void Default_Len_MetatableOnTable()
	{
		// __len on table.
		var result = CompileAndExecute(@"
			local t = {}
			local lenFunc = function(tbl)
				return 42
			end
			local mt = { __len = lenFunc }
			setmetatable(t, mt)
			return #t
		");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public void Default_Eq_SameMetamethod_Works()
	{
		// __eq: both operands must share the same metamethod.
		var result = CompileAndExecute(@"
			local t1 = { id = 1 }
			local t2 = { id = 1 }
			local mt = {
				__eq = function(a, b)
					return a.id == b.id
				end
			}
			setmetatable(t1, mt)
			setmetatable(t2, mt)
			return t1 == t2, t1 ~= t2
		");
		Assert.Equal(LuaValue.True, result[0]);
		Assert.Equal(LuaValue.False, result[1]);
	}

	[Fact]
	public void Default_Eq_DifferentMetamethod_FallbackToReference()
	{
		// __eq: different metamethods — should fall back to reference equality.
		var result = CompileAndExecute(@"
			local t1 = {}
			local t2 = {}
			local mt1 = { __eq = function(a, b) return true end }
			local mt2 = { __eq = function(a, b) return true end }
			setmetatable(t1, mt1)
			setmetatable(t2, mt2)
			return t1 == t2
		");
		// Different metatables, so __eq is NOT called; reference equality → false.
		Assert.Equal(LuaValue.False, result.FirstValue());
	}

	[Fact]
	public void Default_Lt_MetatableOnTable()
	{
		// __lt on tables.
		var result = CompileAndExecute(@"
			local t1 = { value = 10 }
			local t2 = { value = 20 }
			local mt = {
				__lt = function(a, b) return a.value < b.value end
			}
			setmetatable(t1, mt)
			setmetatable(t2, mt)
			return t1 < t2, t2 < t1, t1 > t2
		");
		Assert.Equal(LuaValue.True, result[0]);  // t1 < t2 → true
		Assert.Equal(LuaValue.False, result[1]); // t2 < t1 → false
		Assert.Equal(LuaValue.False, result[2]); // t1 > t2 → false (via __lt swap)
	}

	[Fact]
	public void Default_Le_MetatableOnTable()
	{
		// __le on tables.
		var result = CompileAndExecute(@"
			local t1 = { value = 10 }
			local t2 = { value = 10 }
			local mt = {
				__le = function(a, b) return a.value <= b.value end
			}
			setmetatable(t1, mt)
			setmetatable(t2, mt)
			return t1 <= t2, t1 >= t2, t2 < t1
		");
		Assert.Equal(LuaValue.True, result[0]);  // t1 <= t2 → true
		Assert.Equal(LuaValue.True, result[1]);  // t1 >= t2 → true (via __le swap)
		Assert.Equal(LuaValue.False, result[2]); // t2 < t1 → false
	}

	[Fact]
	public void Default_Concat_MetatableOnTable()
	{
		// __concat on tables.
		var result = CompileAndExecute(@"
			local t1 = { text = 'hello' }
			local t2 = { text = ' world' }
			local mt = {
				__concat = function(a, b) return { text = a.text .. b.text } end
			}
			setmetatable(t1, mt)
			setmetatable(t2, mt)
			local t3 = t1 .. t2
			return t3.text
		");
		Assert.Equal("hello world", result.FirstValue().Str());
	}

	[Fact]
	public void Default_Unm_MetatableOnTable()
	{
		// __unm (unary minus) on table.
		var result = CompileAndExecute(@"
			local t = { value = 42 }
			local mt = {
				__unm = function(a) return { value = -a.value } end
			}
			setmetatable(t, mt)
			local t2 = -t
			return t2.value
		");
		Assert.Equal(-42.0, result.FirstValue().Number());
	}

	[Fact]
	public void Default_Len_Number_Throws()
	{
		// # on a number should throw (not a table/string).
		var ex = Assert.Throws<LuaRuntimeException>(() =>
			CompileAndExecute("return #42"));
		Assert.Contains("length", ex.Message, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void Default_Index_OnString_Throws()
	{
		// Indexing a string should throw in Default mode (strings are not tables).
		var ex = Assert.Throws<LuaRuntimeException>(() =>
			CompileAndExecute("return ('hello')[1]"));
	}

	[Fact]
	public void Default_BitwiseOnTable()
	{
		// __band on tables.
		var result = CompileAndExecute(@"
			local t1 = { v = 0xFF }
			local t2 = { v = 0x0F }
			local mt = {
				__band = function(a, b) return { v = a.v & b.v } end
			}
			setmetatable(t1, mt)
			setmetatable(t2, mt)
			local t3 = t1 & t2
			return t3.v
		");
		Assert.Equal(0x0F, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// C# callback metamethod tests (to isolate LuaNativeFunction issues)
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void Callback_Len_Works()
	{
		// Uses make_callback_mt which sets a C#-backed __len.
		var result = CompileAndExecute(@"
			local t = {}
			make_callback_mt(t)
			return #t
		");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public void Callback_Add_Works()
	{
		// Register a C# callback for __add on a table.
		var state = CreateState();
		state.SetGlobal("setup_add_mt", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length < 1 || args[0].Type != LuaType.Table)
					return [LuaValue.Nil];
				var target = args[0].AsTable();
				var mt = new LuaTable();
				mt.Set(LuaMetatableEvent.Add, new LuaCallbackFunction(
					(ctx2, args2) =>
					{
						var v1 = args2[0].Type == LuaType.Table && args2[0].AsTable().Get(new LuaValue("v")).TryGetNumber(out var n1) ? n1 : 0.0;
						var v2 = args2[1].Type == LuaType.Table && args2[1].AsTable().Get(new LuaValue("v")).TryGetNumber(out var n2) ? n2 : 0.0;
						var resultTable = new LuaTable();
						resultTable.Set(new LuaValue("v"), new LuaValue(v1 + v2));
						return [resultTable];
					},
					"cb_add"));
				target.Metatable = mt;
				return [target];
			}, "setup_add_mt"));

		var context = state.CreateContext();

		var parser = new AsyncLuaParser();
		var block = parser.Parse(@"
			local t1 = { v = 10 }
			local t2 = { v = 20 }
			setup_add_mt(t1)
			setup_add_mt(t2)
			local t3 = t1 + t2
			return t3.v
		");
		var prototype = AsyncLuaCompiler.Compile(block, sourceName: "test");
		var result = AsyncLuaInterpreter.Call(prototype, context);
		Assert.Equal(30.0, result.FirstValue().Number());
	}


	// ═══════════════════════════════════════════════════════════════
	// Advanced metatable tests
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void Advanced_MetatableChain_IndexFallback()
	{
		// __index with a table: accessing a missing key on t1
		// should look up in the __index table.
		var result = CompileAndExecute(@"
			local fallback = { y = 42, z = 999 }
			local t = { x = 10 }
			setmetatable(t, { __index = fallback })
			return t.x, t.y, t.z, t.w
		");
		Assert.Equal(10.0, result[0].Number());   // own key
		Assert.Equal(42.0, result[1].Number());   // from fallback
		Assert.Equal(999.0, result[2].Number());  // from fallback
		Assert.Equal(LuaValue.Nil, result[3]);                         // not found
	}

	[Fact]
	public void Advanced_NewIndex_With_Index_Combined()
	{
		// __index provides defaults, __newindex captures writes to a shadow table.
		var result = CompileAndExecute(@"
			local defaults = { hp = 100, mp = 50 }
			local storage = {}
			local mt = {
				__index = defaults,
				__newindex = function(t, k, v) storage[k] = v end
			}
			local player = {}
			setmetatable(player, mt)
			-- Read defaults.
			local a = player.hp
			-- Write triggers __newindex.
			player.hp = 200
			player.name = 'mage'
			return a, player.hp, player.name, storage.hp, storage.name
		");
		Assert.Equal(100.0, result[0].Number());  // a = defaults.hp captured before write
		Assert.Equal(100.0, result[1].Number());  // player.hp → __index returns defaults.hp (unchanged)
		Assert.Equal(LuaValue.Nil, result[2]);                        // player.name → not in defaults, returns nil
		Assert.Equal(200.0, result[3].Number());  // storage.hp captured by __newindex
		Assert.Equal("mage", result[4].Str()); // storage.name captured by __newindex
	}

	[Fact]
	public void Advanced_Tostring_Metamethod()
	{
		// __tostring should be called by the tostring() function.
		var state = CreateState();
		state.SetGlobal("tostring", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length == 0) return [new LuaValue("nil")];
				var v = args[0];
				var mm = v.Type is LuaType.Table or LuaType.Function or LuaType.UserData or LuaType.Thread ? v.AsObject().Metatable : null;
				if (mm != null && mm.ContainsKey(LuaMetatableEvent.ToString))
				{
					var handler = mm.Get(LuaMetatableEvent.ToString);
					if (handler.Type == LuaType.Function)
						return handler.AsFunction().Invoke(ctx, new[] { v });
				}
				return [new LuaValue(v.ToString())];
			}, "tostring"));

		var context = state.CreateContext();
		var parser = new AsyncLuaParser();
		var block = parser.Parse(@"
			local mt = { __tostring = function(t) return 'Point(' .. t.x .. ', ' .. t.y .. ')' end }
			local p = { x = 3, y = 7 }
			setmetatable(p, mt)
			return tostring(p)
		");
		var prototype = AsyncLuaCompiler.Compile(block, sourceName: "test");
		var result = AsyncLuaInterpreter.Call(prototype, context);
		Assert.Equal("Point(3, 7)", result.FirstValue().Str());
	}

	[Fact]
	public void Advanced_Metatable_GetmetatableProtection()
	{
		// __metatable: when set, getmetatable returns this value instead of the real metatable.
		var state = CreateState();
		// Override getmetatable to respect __metatable protection.
		state.SetGlobal("getmetatable", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length == 0) return [LuaValue.Nil];
				var v = args[0];
				var mt = v.Type is LuaType.Table or LuaType.Function or LuaType.UserData or LuaType.Thread ? v.AsObject().Metatable : null;
				if (mt == null) return [LuaValue.Nil];
				// __metatable protection.
				if (mt.ContainsKey(LuaMetatableEvent.MetaTable))
					return [mt.Get(LuaMetatableEvent.MetaTable)];
				return [mt];
			}, "getmetatable"));

		var context = state.CreateContext();
		var parser = new AsyncLuaParser();
		var block = parser.Parse(@"
			local t = {}
			local realMt = { __add = function(a, b) return 100 end, __metatable = 'protected' }
			setmetatable(t, realMt)
			local protected = getmetatable(t)
			return protected
		");
		var prototype = AsyncLuaCompiler.Compile(block, sourceName: "test");
		var result = AsyncLuaInterpreter.Call(prototype, context);
		Assert.Equal("protected", result.FirstValue().Str()); // __metatable guard returned
	}

	[Fact]
	public void Advanced_MetatableReplacement()
	{
		// Changing metatable at runtime should take effect immediately.
		var result = CompileAndExecute(@"
			local t = {}
			local mt1 = { __add = function(a, b) return 10 end }
			local mt2 = { __add = function(a, b) return 20 end }
			setmetatable(t, mt1)
			local v1 = t + 0
			setmetatable(t, mt2)
			local v2 = t + 0
			setmetatable(t, nil)
			-- After removing metatable, addition should throw or fall through.
			-- But table + table without metatable is a runtime error.
			-- Just return the values from the first two.
			return v1, v2
		");
		Assert.Equal(10.0, result[0].Number());
		Assert.Equal(20.0, result[1].Number());
	}

	[Fact]
	public void Advanced_DefaultMode_Lt_Without_Le()
	{
		// If __lt is present but __le is absent, a <= b should use not (b < a).
		var result = CompileAndExecute(@"
			local t1 = { v = 5 }
			local t2 = { v = 10 }
			local mt = {
				__lt = function(a, b) return a.v < b.v end
			}
			setmetatable(t1, mt)
			setmetatable(t2, mt)
			return t1 < t2, t1 <= t2, t2 <= t1
		");
		Assert.Equal(LuaValue.True, result[0]);   // 5 < 10 → true
		Assert.Equal(LuaValue.True, result[1]);   // 5 <= 10 → not (10 < 5) = not false = true
		Assert.Equal(LuaValue.False, result[2]);  // 10 <= 5 → not (5 < 10) = not true = false
	}

	[Fact]
	public void Advanced_DefaultMode_Le_Without_Lt()
	{
		// If __le is present but __lt is absent, a < b should use not (b <= a).
		var result = CompileAndExecute(@"
			local t1 = { v = 5 }
			local t2 = { v = 10 }
			local mt = {
				__le = function(a, b) return a.v <= b.v end
			}
			setmetatable(t1, mt)
			setmetatable(t2, mt)
			return t1 <= t2, t1 < t2, t2 < t1
		");
		Assert.Equal(LuaValue.True, result[0]);   // 5 <= 10 → true
		Assert.Equal(LuaValue.True, result[1]);   // 5 < 10 → not (10 <= 5) = not false = true
		Assert.Equal(LuaValue.False, result[2]);  // 10 < 5 → not (5 <= 10) = not true = false
	}

	[Fact]
	public void Advanced_Call_MultipleReturns()
	{
		// __call metamethod that returns multiple values.
		var result = CompileAndExecute(@"
			local mt = {
				__call = function(t, a, b, c)
					return a + 1, b + 2, c + 3
				end
			}
			local t = {}
			setmetatable(t, mt)
			return t(10, 20, 30)
		");
		Assert.Equal(11.0, result[0].Number());
		Assert.Equal(22.0, result[1].Number());
		Assert.Equal(33.0, result[2].Number());
	}

	[Fact]
	public void Advanced_MultipleMetamethods_SameTable()
	{
		// One metatable with __add, __sub, __mul, __div all at once.
		var result = CompileAndExecute(@"
			local mt = {
				__add = function(a, b) return a.v + b.v end,
				__sub = function(a, b) return a.v - b.v end,
				__mul = function(a, b) return a.v * b.v end,
			}
			local t1 = { v = 10 }
			local t2 = { v = 3 }
			setmetatable(t1, mt)
			setmetatable(t2, mt)
			return t1 + t2, t1 - t2, t1 * t2
		");
		Assert.Equal(13.0, result[0].Number());
		Assert.Equal(7.0, result[1].Number());
		Assert.Equal(30.0, result[2].Number());
	}

	[Fact]
	public void Advanced_Len_Overrides_IntrinsicLength()
	{
		// __len on a table should override the intrinsic # operator,
		// even when the table has array elements.
		var result = CompileAndExecute(@"
			local t = { 10, 20, 30, 40, 50 }  -- array with 5 elements
			local mt = { __len = function(tbl) return 99 end }
			setmetatable(t, mt)
			return #t
		");
		Assert.Equal(99.0, result.FirstValue().Number());
	}

	[Fact]
	public void Advanced_Concat_MultipleMixed()
	{
		// __concat on a table: concatenating a string with a table that has __concat.
		var result = CompileAndExecute(@"
			local mt = {
				__concat = function(a, b) return tostring(a) .. '_' .. tostring(b) end
			}
			local t = {}
			setmetatable(t, mt)
			return 'hello' .. t
		");
		// Result is 'hello_' + tostring(t) which looks like 'hello_table: 0x...'
		Assert.StartsWith("hello_table:", result.FirstValue().Str());
	}

	[Fact]
	public void Advanced_Index_Function_Works()
	{
		// __index as a function: the function receives the table and key.
		var result = CompileAndExecute(@"
			local mt = {
				__index = function(t, k)
					return 'key_' .. k
				end
			}
			local t = { x = 10 }
			setmetatable(t, mt)
			return t.x, t.y
		");
		Assert.Equal(10.0, result[0].Number());     // own key
		Assert.Equal("key_y", result[1].Str());  // via __index function
	}

	[Fact]
	public void Advanced_ErrorInMetamethod_Propagates()
	{
		// When a metamethod throws, the error should propagate to the caller.
		var ex = Assert.Throws<LuaRuntimeException>(() =>
			CompileAndExecute(@"
				local mt = {
					__add = function(a, b) throw 'boom from __add' end
				}
				local t = {}
				setmetatable(t, mt)
				return t + 0
			"));
		Assert.Contains("boom from __add", ex.Message);
	}

	[Fact]
	public void Advanced_DefaultMode_NoMetamethod_ThrowsOnTable()
	{
		// In Default mode, tables without metamethods should throw on arithmetic.
		var ex = Assert.Throws<LuaRuntimeException>(() =>
			CompileAndExecute("local t = {}; return t + 0"));
		Assert.Contains("non-number", ex.Message, StringComparison.OrdinalIgnoreCase);
	}

}
