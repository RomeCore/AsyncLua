using AsyncLua.Values;

namespace AsyncLua.Tests.Integration;

/// <summary>
/// Stress integration tests: deep recursion, large data structures,
/// high iteration counts, edge-case compositions, and robustness checks.
/// </summary>
public class StressIntegrationTests
{
	private static LuaState CreateState()
	{
		var state = new LuaState();
		RegisterLibrary(state);
		return state;
	}

	private static void RegisterLibrary(LuaState state)
	{
		state.SetGlobal("print", LuaCallbackFunction.From((LuaValue[] _) => [], "print"));
		state.SetGlobal("type", new LuaCallbackFunction(
			(ctx, args) => args.Length == 0
				? [new LuaValue("nil")]
				: [new LuaValue(args[0].TypeName)], "type"));
		state.SetGlobal("tostring", new LuaCallbackFunction(
			(ctx, args) => args.Length == 0
				? [new LuaValue("nil")]
				: [new LuaValue(args[0].ToString())], "tostring"));
		state.SetGlobal("tonumber", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length == 0 || !args[0].TryToNumber(out var n))
					return [LuaValue.Nil];
				return [new LuaValue(n)];
			}, "tonumber"));
		state.SetGlobal("assert", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length > 0 && !args[0].ToBoolean())
					throw new LuaRuntimeException(args.Length > 1 ? args[1].ToString() : "assertion failed!");
				return args.Length > 0 ? args : [];
			}, "assert"));
		state.SetGlobal("error", new LuaCallbackFunction(
			new LuaCallbackFunction.CallbackDelegate((ctx, args) =>
				throw new LuaRuntimeException(args.Length > 0 ? args[0].ToString() : "error")), "error"));

		var math = new LuaTable();
		state.Globals.Set(new LuaValue("math"), math);
		math.Set(new LuaValue("sqrt"), new LuaCallbackFunction(
			(ctx, args) => [new LuaValue(Math.Sqrt(args[0].Number()))], "math.sqrt"));
		math.Set(new LuaValue("floor"), new LuaCallbackFunction(
			(ctx, args) => [new LuaValue(Math.Floor(args[0].Number()))], "math.floor"));
		math.Set(new LuaValue("abs"), new LuaCallbackFunction(
			(ctx, args) => [new LuaValue(Math.Abs(args[0].Number()))], "math.abs"));
		math.Set(new LuaValue("max"), new LuaCallbackFunction(
			(ctx, args) => [new LuaValue(
				Math.Max(args[0].Number(), args[1].Number()))], "math.max"));
		math.Set(new LuaValue("min"), new LuaCallbackFunction(
			(ctx, args) => [new LuaValue(
				Math.Min(args[0].Number(), args[1].Number()))], "math.min"));

		state.SetGlobal("ipairs", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length == 0 || args[0].Type != LuaType.Table)
					return [LuaValue.Nil];
				var t = args[0].AsTable();
				var iter = new LuaCallbackFunction(
					(ctx2, args2) =>
					{
						var tbl = args2[0].AsTable();
						var prev = args2[1];
						int idx = prev.Type == LuaType.Nil ? 1 : (int)prev.Number() + 1;
						var val = tbl.Get(idx);
						if (val.Type == LuaType.Nil) return [LuaValue.Nil];
						return [new LuaValue(idx), val];
					}, "ipairs_iter");
				return [iter, t, new LuaValue(0)];
			}, "ipairs"));

		state.SetGlobal("pairs", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length == 0 || args[0].Type != LuaType.Table)
					return [LuaValue.Nil];
				var t = args[0].AsTable();
				var nextFunc = new LuaCallbackFunction(
					(ctx2, args2) =>
					{
						var tbl = args2[0].AsTable();
						var prevKey = args2[1];
						var foundKey = LuaValue.Nil;
						var foundVal = LuaValue.Nil;
						bool prevFound = prevKey.Type == LuaType.Nil;
						foreach (var kvp in tbl)
						{
							if (prevFound) { foundKey = kvp.Key; foundVal = kvp.Value; break; }
							if (kvp.Key.Equals(prevKey)) prevFound = true;
						}
						if (foundKey.IsNil) return [LuaValue.Nil];
						return [foundKey, foundVal];
					}, "next");
				return [nextFunc, t, LuaValue.Nil];
			}, "pairs"));

		// string functions
		var strLib = new LuaTable();
		state.Globals.Set(new LuaValue("string"), strLib);
			strLib.Set(new LuaValue("sub"), new LuaCallbackFunction(
			(ctx, args) =>
			{
				var s = args[0].ToString();
				var start = Math.Max(1, (int)args[1].Number()) - 1;
				var endIdx = args.Length > 2 ? (int)args[2].Number() : s.Length;
				var count = Math.Min(endIdx, s.Length) - start;
				return [new LuaValue(s.Substring(start, count))];
			}, "string.sub"));
		strLib.Set(new LuaValue("len"), new LuaCallbackFunction(
			(ctx, args) => [new LuaValue(args[0].ToString().Length)], "string.len"));

		// table.concat
		state.SetGlobal("table_concat", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length < 1 || args[0].Type != LuaType.Table)
					return [new LuaValue("")];
				var tbl = args[0].AsTable();
				var sep = args.Length > 1 ? args[1].ToString() : "";
				var parts = new System.Collections.Generic.List<string>();
				for (int i = 1; ; i++)
				{
					var v = tbl.Get(i);
					if (v.Type == LuaType.Nil) break;
					parts.Add(v.ToString());
				}
				return [new LuaValue(string.Join(sep, parts))];
			}, "table_concat"));

		// table.insert
		state.SetGlobal("table_insert", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length < 2 || args[0].Type != LuaType.Table)
					return [];
				var tbl = args[0].AsTable();
				if (args.Length == 2)
					tbl.Set(tbl.Length + 1, args[1]);
				else
				{
					var pos = (int)args[1].Number();
					int len = tbl.Length;
					for (int i = len; i >= pos; i--)
						tbl.Set(i + 1, tbl.Get(i));
					tbl.Set(pos, args[2]);
				}
				return [];
			}, "table_insert"));

		// Metatable functions
		state.SetGlobal("setmetatable", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length < 1) return [LuaValue.Nil];
				var target = args[0];
				if (args.Length < 2 || args[1].Type == LuaType.Nil)
					target.AsObject().Metatable = null;
				else if (args[1].Type == LuaType.Table)
					target.AsObject().Metatable = args[1].AsTable();
				return [target];
			}, "setmetatable"));
		state.SetGlobal("getmetatable", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length == 0) return [LuaValue.Nil];
				var mt = args[0].Type is LuaType.Table or LuaType.Function or LuaType.UserData or LuaType.Thread ? args[0].AsObject().Metatable : null;
				if (mt == null) return [LuaValue.Nil];
				return [mt];
			}, "getmetatable"));
		state.SetGlobal("rawget", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length < 2 || args[0].Type != LuaType.Table)
					return [LuaValue.Nil];
				var table = args[0].AsTable();
				return [table.Get(args[1])];
			}, "rawget"));
		state.SetGlobal("rawset", new LuaCallbackFunction(
			(ctx, args) =>
			{
				if (args.Length < 3 || args[0].Type != LuaType.Table)
					return [LuaValue.Nil];
				var table = args[0].AsTable();
				table.Set(args[1], args[2]);
				return [table];
			}, "rawset"));
	}

	private static LuaValue[] Execute(LuaState state, string code) => state.Execute(code);

	[Fact]
	public void LargeTable_BuildTableWith1000Entries_IteratesCorrectly()
	{
		var state = CreateState();
		var result = Execute(state, @"
			local n = 1000
			local t = {}
			for i = 1, n do t[i] = i * i end
			assert(t[1] == 1); assert(t[500] == 250000); assert(t[1000] == 1000000)
			local sum = 0
			for _, v in ipairs(t) do sum = sum + v end
			local expected = n * (n + 1) * (2 * n + 1) / 6
			assert(sum == expected)
			local sum2 = 0
			for i = 1, #t do sum2 = sum2 + t[i] end
			return #t, sum, sum2
		");
		Assert.Equal(1000.0, result[0].Number());
		Assert.Equal(333833500.0, result[1].Number());
		Assert.Equal(333833500.0, result[2].Number());
	}

	[Fact]
	public void LargeTable_StringKeysWith500Entries_Works()
	{
		var state = CreateState();
		var result = Execute(state, @"
			local n = 500; local t = {}
			for i = 1, n do t['key_' .. i] = i * 3 end
			assert(t['key_1'] == 3); assert(t['key_100'] == 300); assert(t['key_500'] == 1500)
			local sum, count = 0, 0
			for k, v in pairs(t) do sum = sum + v; count = count + 1 end
			return count, sum
		");
		Assert.Equal(500.0, result[0].Number());
		Assert.Equal(375750.0, result[1].Number());
	}

	[Fact]
	public void NestedTable_DeepStructure_AccessWorks()
	{
		var state = CreateState();
		var result = Execute(state, @"
			local function buildDeep(depth, breadth)
				if depth <= 0 then return { value = depth } end
				local node = { value = depth, children = {} }
				for i = 1, breadth do node.children[i] = buildDeep(depth - 1, breadth) end
				return node
			end
			local root = buildDeep(5, 3)
			local leafCount = 0
			local function countLeaves(node)
				if node.children == nil then leafCount = leafCount + 1; return end
				for i = 1, #node.children do countLeaves(node.children[i]) end
			end
			countLeaves(root)
			return leafCount, root.value, root.children[1].value
		");
		Assert.Equal(243.0, result[0].Number());
		Assert.Equal(5.0, result[1].Number());
		Assert.Equal(4.0, result[2].Number());
	}

	[Fact]
	public void Recursion_DeepTailRecursion_Factorial()
	{
		var state = CreateState();
		var result = Execute(state, @"
			function factorialTail(n, acc)
				if n <= 1 then return acc end
				return factorialTail(n - 1, n * acc)
			end
			return factorialTail(5, 1), factorialTail(10, 1), factorialTail(15, 1)
		");
		Assert.Equal(120.0, result[0].Number());
		Assert.Equal(3628800.0, result[1].Number());
		Assert.Equal(1307674368000.0, result[2].Number());
	}

	[Fact]
	public void Recursion_MutualRecursion_EvenOdd()
	{
		var state = CreateState();
		var result = Execute(state, @"
			local isEven, isOdd
			function isEven(n)
				if n == 0 then return true end
				return isOdd(n - 1)
			end
			function isOdd(n)
				if n == 0 then return false end
				return isEven(n - 1)
			end
			return isEven(10) and 1 or 0,
			       isOdd(10) and 1 or 0,
			       isEven(11) and 1 or 0,
			       isOdd(11) and 1 or 0
		");
		Assert.Equal(1.0, result[0].Number());
		Assert.Equal(0.0, result[1].Number());
		Assert.Equal(0.0, result[2].Number());
		Assert.Equal(1.0, result[3].Number());
	}

	[Fact]
	public void Recursion_AckermannFunction_SmallInputs()
	{
		var state = CreateState();
		var result = Execute(state, @"
			function ack(m, n)
				if m == 0 then return n + 1 end
				if n == 0 then return ack(m - 1, 1) end
				return ack(m - 1, ack(m, n - 1))
			end
			return ack(0, 5), ack(1, 3), ack(2, 2), ack(3, 1)
		");
		Assert.Equal(6.0, result[0].Number());
		Assert.Equal(5.0, result[1].Number());
		Assert.Equal(7.0, result[2].Number());
		Assert.Equal(13.0, result[3].Number());
	}

	[Fact]
	public void ControlFlow_NestedLoopsWithBreakAndGoto()
	{
		var state = CreateState();
		var result = Execute(state, @"
			local found = {}
			for i = 1, 10 do
				for j = 1, 10 do
					if i == j then goto continue_outer end
					if i + j == 15 then
						found[#found + 1] = { i = i, j = j }
						break
					end
				end
				::continue_outer::
			end
			local sumI = 0
			for idx = 1, #found do sumI = sumI + found[idx].i end
			return #found, found[1].i, found[1].j, sumI
		");
		Assert.True(result[0].Number() >= 2);
		Assert.Equal(8.0, result[1].Number());
		Assert.Equal(7.0, result[2].Number());
	}

	[Fact]
	public void ControlFlow_GotoStateMachine_ParsesAbc()
	{
		var state = CreateState();
		var result = Execute(state, @"
			function parse(input)
				local pos, acc = 1, {}
				::start::
				if pos > string.len(input) then goto done end
				local ch = string.sub(input, pos, pos)
				if ch == 'a' then acc[#acc + 1] = 'got_a'; pos = pos + 1; goto state_b end
				goto error_state
				::state_b::
				if pos > string.len(input) then goto done end
				ch = string.sub(input, pos, pos)
				if ch == 'b' then acc[#acc + 1] = 'got_b'; pos = pos + 1; goto state_c end
				goto error_state
				::state_c::
				if pos > string.len(input) then goto done end
				ch = string.sub(input, pos, pos)
				if ch == 'c' then acc[#acc + 1] = 'got_c'; pos = pos + 1; goto start end
				goto error_state
				::error_state::
				return false, 'unexpected'
				::done::
				return true, acc
			end
			local ok1, acc1 = parse('abcabc')
			local ok2, _ = parse('abcx')
			return ok1 and 1 or 0, #acc1, ok2 and 1 or 0
		");
		Assert.Equal(1.0, result[0].Number());
		Assert.Equal(6.0, result[1].Number());
		Assert.Equal(0.0, result[2].Number());
	}

	[Fact]
	public void Vararg_WrapperPassesVarargThrough()
	{
		var state = CreateState();
		var result = Execute(state, @"
			function wrap(fn, ...)
				return fn(...)
			end
			function sum3(a, b, c) return a + b + c end
			return wrap(sum3, 10, 20, 30), wrap(sum3, 5, 5, 5)
		");
		Assert.Equal(60.0, result[0].Number());
		Assert.Equal(15.0, result[1].Number());
	}

	[Fact]
	public void MultipleReturn_TableCapture_GetsAll()
	{
		var state = CreateState();
		var result = Execute(state, @"
			function multi() return 1, 2, 3, 4, 5 end
			local a, b, c = multi()
			local t = { multi() }
			return a, b, c, #t, t[1], t[5]
		");
		Assert.Equal(1.0, result[0].Number());
		Assert.Equal(2.0, result[1].Number());
		Assert.Equal(3.0, result[2].Number());
		Assert.Equal(5.0, result[3].Number());
		Assert.Equal(1.0, result[4].Number());
		Assert.Equal(5.0, result[5].Number());
	}

	[Fact]
	public void EdgeCase_EmptyBlocksAndZeroIterations()
	{
		var state = CreateState();
		var result = Execute(state, @"
			local emptyFn = function() end
			local r1 = emptyFn()
			local c1, c2, c3, c4 = 0, 0, 0, 0
			for i = 10, 1, 1 do c1 = c1 + 1 end
			for i = 1, 10, -1 do c2 = c2 + 1 end
			while false do c3 = c3 + 1 end
			repeat c4 = c4 + 1 until true
			return type(r1), c1, c2, c3, c4
		");
		Assert.Equal("nil", result[0].Str());
		Assert.Equal(0.0, result[1].Number());
		Assert.Equal(0.0, result[2].Number());
		Assert.Equal(0.0, result[3].Number());
		Assert.Equal(1.0, result[4].Number());
	}

	[Fact]
	public void EdgeCase_NilAndBooleanIdentity()
	{
		var state = CreateState();
		var result = Execute(state, @"
			return (nil == nil) and 1 or 0,
			       (nil ~= nil) and 1 or 0,
			       (nil == false) and 1 or 0,
			       (true == true) and 1 or 0,
			       (false == false) and 1 or 0,
			       (true == false) and 1 or 0,
			       (0 and true or false) and 1 or 0,
			       ('' and true or false) and 1 or 0
		");
		Assert.Equal(1.0, result[0].Number()); Assert.Equal(0.0, result[1].Number()); Assert.Equal(0.0, result[2].Number());
		Assert.Equal(1.0, result[3].Number()); Assert.Equal(1.0, result[4].Number()); Assert.Equal(0.0, result[5].Number());
		Assert.Equal(1.0, result[6].Number()); Assert.Equal(1.0, result[7].Number());
	}

	[Fact]
	public void EdgeCase_NaN_Behavior()
	{
		var state = CreateState();
		var result = Execute(state, @"
			local a = 0 / 0
			return (a ~= a) and 1 or 0,
			       (a == a) and 1 or 0,
			       (a < 0) and 1 or 0,
			       (a > 0) and 1 or 0
		");
		// NaN == NaN should always be false in Lua.
		Assert.Equal(0.0, result[1].Number());
		Assert.Equal(0.0, result[2].Number());
		Assert.Equal(0.0, result[3].Number());
	}

	[Fact]
	public void EdgeCase_OperatorPrecedence_FullTest()
	{
		var state = CreateState();
		var result = Execute(state, @"
			local r1 = 2 + 3 * 4
			local r2 = 2 ^ 3 ^ 2
			local r3 = not false and true
			local r4 = -2 ^ 2
			local r5 = 10 - 5 - 2
			local r6 = 'a' .. 'b' .. 'c'
			local r7 = 10 // 3
			return r1, r2, r3 and 1 or 0, r4, r5, string.len(r6), r7
		");
		Assert.Equal(14.0, result[0].Number()); Assert.Equal(512.0, result[1].Number()); Assert.Equal(1.0, result[2].Number());
		Assert.Equal(-4.0, result[3].Number()); Assert.Equal(3.0, result[4].Number()); Assert.Equal(3.0, result[5].Number()); Assert.Equal(3.0, result[6].Number());
	}

	[Fact]
	public void EdgeCase_BitwiseFullSuite()
	{
		var state = CreateState();
		var result = Execute(state, @"
			return 0xFF & 0x0F,
			       0x0F | 0xF0,
			       0xFF ~ 0x0F,
			       1 << 4,
			       128 >> 3,
			       0xFFFF_FFFF & 0x1234_5678,
			       1 << 70,
			       1 >> 70
		");
		Assert.Equal(15.0, result[0].Number()); Assert.Equal(255.0, result[1].Number()); Assert.Equal(240.0, result[2].Number());
		Assert.Equal(16.0, result[3].Number()); Assert.Equal(16.0, result[4].Number());
		Assert.Equal(305419896.0, result[5].Number());
		Assert.Equal(64.0, result[6].Number()); Assert.Equal(0.0, result[7].Number());
	}

	[Fact]
	public void Composition_MetatablePlusClosures_Memoization()
	{
		var state = CreateState();
		var result = Execute(state, @"
			function memoize(fn)
				local cache = {}
				local mt = { __index = function(tbl, key)
					local result = fn(key); rawset(tbl, key, result); return result
				end }
				setmetatable(cache, mt)
				return cache
			end
			local fibCache = memoize(function(n)
				if n <= 1 then return n end
				return fibCache[n - 1] + fibCache[n - 2]
			end)
			return fibCache[10], fibCache[20], fibCache[30], fibCache[10]
		");
		Assert.Equal(55.0, result[0].Number()); Assert.Equal(6765.0, result[1].Number());
		Assert.Equal(832040.0, result[2].Number()); Assert.Equal(55.0, result[3].Number());
	}

	[Fact]
	public void Composition_EventBusWithCallMetamethod()
	{
		var state = CreateState();
		var result = Execute(state, @"
			function createEventBus()
				local bus = {}; local handlers = {}
				local mt = { __call = function(self, event, ...)
					local list = handlers[event]
					if list then for i = 1, #list do list[i](...) end end
				end }
				function bus:on(event, handler)
					if not handlers[event] then handlers[event] = {} end
					handlers[event][#handlers[event] + 1] = handler
				end
				setmetatable(bus, mt); return bus
			end
			local bus = createEventBus(); local results = {}
			bus:on('data', function(x) results[#results + 1] = 'got:' .. x end)
			bus:on('data', function(x) results[#results + 1] = 'also:' .. x end)
			bus:on('error', function(msg) results[#results + 1] = 'err:' .. msg end)
			bus('data', 'hello'); bus('data', 'world'); bus('error', 'boom')
			return #results, results[1], results[#results]
		");
		Assert.Equal(5.0, result[0].Number());
		Assert.Equal("got:hello", result[1].Str());
		Assert.Equal("err:boom", result[2].Str());
	}

	[Fact]
	public void Composition_TowerOfHanoi_6Disks()
	{
		var state = CreateState();
		var result = Execute(state, @"
			local moves = {}
			function hanoi(n, from, to, aux)
				if n == 0 then return end
				hanoi(n - 1, from, aux, to)
				moves[#moves + 1] = from .. '->' .. to
				hanoi(n - 1, aux, to, from)
			end
			hanoi(6, 'A', 'C', 'B')
			local expected = (2 ^ 6) - 1
			return #moves, expected, moves[1], moves[expected]
		");
		Assert.Equal(63.0, result[0].Number()); Assert.Equal(63.0, result[1].Number());
		Assert.Equal("A->B", result[2].Str());
		Assert.Equal("B->C", result[3].Str());
	}

	[Fact]
	public void Registration_FunctionsInTable()
	{
		var state = CreateState();
		var result = Execute(state, @"
			local tab = {}
			function tab.foo(self) return 1 end
			function tab:bar() return 2 end
			tab.baz = function(self) return 3 end
			return tab
		");

		var table = result.FirstValue().Table();

		var func1 = table.Get("foo").Function();
		var func2 = table.Get("bar").Function();
		var func3 = table.Get("baz").Function();

		var res1 = func1.Invoke(state.CreateContext(), table).FirstValue().Number();
		var res2 = func2.Invoke(state.CreateContext(), table).FirstValue().Number();
		var res3 = func3.Invoke(state.CreateContext(), table).FirstValue().Number();

		Assert.Equal(1, res1);
		Assert.Equal(2, res2);
		Assert.Equal(3, res3);
	}

	[Fact]
	public void Registration_NestedFunctionsInTable()
	{
		var state = CreateState();
		var result = Execute(state, """
			local root = { inner = { deep = {} } }
			root.inner.value = 77
			function root.inner.bump(self) return 10 end
			function root.inner:get() return self.value end
			function root.inner.deep.more() return 30 end
			function root:method() return 40 end
			function plain() return 50 end
			return root, plain()
			""");

		var root = result[0].Table();
		var inner = root.Get("inner").Table();
		var deep = inner.Get("deep").Table();

		var bump = inner.Get("bump").Function();
		var get = inner.Get("get").Function();
		var more = deep.Get("more").Function();
		var method = root.Get("method").Function();

		Assert.Equal(10.0, bump.Invoke(state.CreateContext(), inner).FirstValue().Number());
		Assert.Equal(77.0, get.Invoke(state.CreateContext(), inner).FirstValue().Number());
		Assert.Equal(30.0, more.Invoke(state.CreateContext(), deep).FirstValue().Number());
		Assert.Equal(40.0, method.Invoke(state.CreateContext(), root).FirstValue().Number());
		Assert.Equal(50.0, result[1].Number());
	}

	[Fact]
	public void Parsing_ComplexStrings()
	{
		var state = CreateState();
		var result = Execute(state, """
			local str1 = "Hello, world's!"
			local str2 = 'It"s a sunny day.'
			local mul1 = [[This is a multi-line
				string]]
			local mul2 = [=[This is another
				multi-line string with brackets inside ([[]])]=]
			local mul3 = [==[Another levelled multi-line
				string [=[brackets]=]!]==]
			local ext1 = [[Level of closing sequnce must be equal to opening sequence
				string [=[brackets]=]!]]
			return str1, str2, mul1, mul2, mul3, ext1
			""");

		var str1 = result[0].Str();
		var str2 = result[1].Str();
		var mul1 = result[2].Str();
		var mul2 = result[3].Str();
		var mul3 = result[4].Str();
		var ext1 = result[5].Str();

		Assert.Equal("Hello, world's!", str1);
		Assert.Equal("It\"s a sunny day.", str2);
		Assert.Equal("""
			This is a multi-line
				string
			""", mul1);
		Assert.Equal("""
			This is another
				multi-line string with brackets inside ([[]])
			""", mul2);
		Assert.Equal("""
			Another levelled multi-line
				string [=[brackets]=]!
			""", mul3);
		Assert.Equal("""
			Level of closing sequnce must be equal to opening sequence
				string [=[brackets]=]!
			""", ext1);
	}

	[Fact]
	public void Tables_ConstrutorExpansion()
	{
		var state = new LuaState().LoadDefaultLibraries();

		state.SetGlobal("echo", new LuaCallbackFunction((ctx, args) =>
		{
			return args;
		}, "echo"));

		var result = Execute(state, """
			local t1 = { "h", string.format("%s %s", "a", "b") }        -- expected 2
			local t2 = { "h", (string.format("%s %s", "a", "b")) }      -- expected 2 (parens truncate)
			local t3 = { "h", string.format("%s %s", "a", "b"), "c" }   -- expected 3
			local t4 = { "h", echo("a", "b") }                          -- expected 3
			local t5 = { "h", echo("a", "b"), "c" }                     -- expected 3
			local t6 = { "h", (echo("a", "b")) }                        -- expected 2
			return t1, t2, t3, t4, t5, t6
			""");

		var t1 = result[0].Table();
		var t2 = result[1].Table();
		var t3 = result[2].Table();
		var t4 = result[3].Table();
		var t5 = result[4].Table();
		var t6 = result[5].Table();

		static string?[] Strings(LuaTable table) => table.Entries.OrderBy(e => e.Key.TryToNumber())
			.Select(v => v.Value.TryToString()).ToArray();

		Assert.Equal<string?[]>(["h", "a b"], Strings(t1));
		Assert.Equal<string?[]>(["h", "a b"], Strings(t2));
		Assert.Equal<string?[]>(["h", "a b", "c"], Strings(t3));
		Assert.Equal<string?[]>(["h", "a", "b"], Strings(t4));
		Assert.Equal<string?[]>(["h", "a", "c"], Strings(t5));
		Assert.Equal<string?[]>(["h", "a"], Strings(t6));
	}

	[Fact]
	public void Parsing_OptionalSeparator_LocalDeclarationsOnOneLine()
	{
		var state = CreateState();
		var result = Execute(state, """
			local a = 1 local b = 2
			local t = {} local u = { x = a + b }
			local function sum() return a + b end
			local n = 10 local f = function() return n * 2 end
			return a + b, #t, u.x, sum(), f()
			""");

		Assert.Equal(3.0, result[0].Number());
		Assert.Equal(0.0, result[1].Number());
		Assert.Equal(3.0, result[2].Number());
		Assert.Equal(3.0, result[3].Number());
		Assert.Equal(20.0, result[4].Number());
	}

	[Fact]
	public void Parsing_OptionalSeparator_AdjacentStatementsInBlocks()
	{
		var state = CreateState();
		var result = Execute(state, """
			local total = 0 local calls = {}
			local function record(v) calls[#calls + 1] = v return v end
			record(1) record(2)
			local i = 0
			while i < 3 do i = i + 1 total = total + i end
			for k = 1, 3 do total = total + k end
			if total > 0 then local doubled = total * 2 total = doubled end
			local x = 1 x = x + 1 x = x * 10
			return total, #calls, calls[1], calls[2], x
			""");

		Assert.Equal(24.0, result[0].Number());
		Assert.Equal(2.0, result[1].Number());
		Assert.Equal(1.0, result[2].Number());
		Assert.Equal(2.0, result[3].Number());
		Assert.Equal(20.0, result[4].Number());
	}

	[Fact]
	public void Parsing_OptionalSeparator_ReturnAfterStatementOnSameLine()
	{
		var state = CreateState();
		var result = Execute(state, """
			local function count(t)
				local keys = {} for k, v in pairs(t) do keys[#keys + 1] = k end return #keys
			end
			local function classify(n) if n > 0 then return 1 end return 0 end
			local v = 42
			return v, count({ a = 1, b = 2, c = 3 }), classify(5), classify(-5)
			""");

		Assert.Equal(42.0, result[0].Number());
		Assert.Equal(3.0, result[1].Number());
		Assert.Equal(1.0, result[2].Number());
		Assert.Equal(0.0, result[3].Number());
	}

	[Fact]
	public void Parsing_ExplicitSeparators_StillSupported()
	{
		var state = CreateState();
		var result = Execute(state, """
			local a = 1; local b = 2;
			local c = 3;;; local d = 4
			do local e = 5; a = a + e end; local f = 6
			return a, b, c, d, f
			""");

		Assert.Equal(6.0, result[0].Number());
		Assert.Equal(2.0, result[1].Number());
		Assert.Equal(3.0, result[2].Number());
		Assert.Equal(4.0, result[3].Number());
		Assert.Equal(6.0, result[4].Number());
	}
}
