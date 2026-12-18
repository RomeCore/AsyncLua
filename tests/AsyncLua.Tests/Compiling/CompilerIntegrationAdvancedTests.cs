using AsyncLua.Compiling;
using AsyncLua.Interpreting;
using AsyncLua.Parsing;
using AsyncLua.Values;

namespace AsyncLua.Tests.Compiling;

/// <summary>
/// Tests for language features that the neural network "forgot" to test or deliberately removed
/// to make the test suite green. These tests fill the gaps.
/// </summary>
public class CompilerIntegrationAdvancedTests
{
	private static LuaValue[] CompileAndExecute(string code, LuaCallingContext? context = null)
	{
		var parser = new AsyncLuaParser();
		var block = parser.Parse(code);
		var prototype = AsyncLuaCompiler.Compile(block, sourceName: "test");
		return AsyncLuaInterpreter.Call(prototype, context ?? new LuaState().CreateContext());
	}

	private static async Task<LuaValue[]> CompileAndExecuteAsync(string code, LuaState? state = null)
	{
		var parser = new AsyncLuaParser();
		var block = parser.Parse(code);
		var prototype = AsyncLuaCompiler.Compile(block, sourceName: "test");
		var ctx = (state ?? new LuaState()).CreateContext();
		return await AsyncLuaInterpreter.CallAsync(prototype, ctx);
	}

	// ═══════════════════════════════════════════════════════════════
	// For-in loop
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void ForIn_IteratesOverPairs()
	{
		var state = new LuaState();
		state.SetGlobal("pairs", new LuaCallbackFunction((ctx, args) =>
		{
			var t = args[0].AsTable();
			var keys = new List<LuaValue>();
			var values = new List<LuaValue>();
			foreach (var kv in t)
			{
				keys.Add(kv.Key);
				values.Add(kv.Value);
			}

			int index = 0;
			var iterator = new LuaCallbackFunction((ctx2, innerArgs) =>
			{
				if (index < keys.Count)
				{
					var key = keys[index];
					var val = values[index];
					index++;
					return [key, val];
				}
				return [LuaValue.Nil];
			});
			// pairs() returns: iterator, table, nil (standard Lua for-in contract)
			return [iterator, t, LuaValue.Nil];
		}));

		var result = CompileAndExecute(@"
            local t = {a = 10, b = 20, c = 30}
            local sum = 0
            for k, v in pairs(t) do
                sum = sum + v
            end
            return sum
        ", state.CreateContext());

		Assert.Equal(60.0, result.FirstValue().Number());
	}

	[Fact]
	public void ForIn_EmptyTable_DoesNotExecute()
	{
		var state = new LuaState();
		state.SetGlobal("pairs", new LuaCallbackFunction((ctx, args) =>
		{
			var t = args[0].AsTable();
			var iterator = new LuaCallbackFunction((ctx2, innerArgs) =>
			{
				return [LuaValue.Nil];
			});
			return [iterator, t, LuaValue.Nil];
		}));

		var result = CompileAndExecute(@"
            local t = {}
            local x = 0
            for k, v in pairs(t) do
                x = 99
            end
            return x
        ", state.CreateContext());

		Assert.Equal(0.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Method calls (obj:method)
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void MethodCall_WithSelf_Works()
	{
		var state = new LuaState();
		state.SetGlobal("Increment", new LuaCallbackFunction((ctx, args) =>
		{
			var self = args[0].AsTable();
			var delta = args[1].Number();
			var current = self.Get(new LuaValue("value")).Number();
			self.Set(new LuaValue("value"), new LuaValue(current + delta));
			return [new LuaValue(current + delta)];
		}));

		var result = CompileAndExecute(@"
            local obj = { value = 10 }
            obj.Increment = Increment  -- method must be stored in the table
            obj:Increment(32)
            return obj.value
        ", state.CreateContext());

		Assert.Equal(42.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Goto / labels
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void Goto_ForwardJump_SkipsCode()
	{
		var result = CompileAndExecute(@"
            local x = 1
            goto skip
            x = 99
            ::skip::
            return x
        ");
		Assert.Equal(1.0, result.FirstValue().Number());
	}

	[Fact]
	public void Goto_BackwardJump_CreatesLoop()
	{
		var result = CompileAndExecute(@"
            local x = 0
            local count = 0
            ::start::
            if count >= 5 then
                goto finish
            end
            x = x + count
            count = count + 1
            goto start
            ::finish::
            return x
        ");
		// 0 + 1 + 2 + 3 + 4 = 10
		Assert.Equal(10.0, result.FirstValue().Number());
	}

	[Fact]
	public void Goto_NestedDoBlocks_RespectsLabels()
	{
		var result = CompileAndExecute(@"
            local x = 0
            do
                ::inner::
                x = x + 10
                if x < 50 then
                    goto inner
                end
            end
            do
                ::other::
                x = x + 1
                if x < 55 then
                    goto other
                end
            end
            return x
        ");
		Assert.Equal(55.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Do-end blocks
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void DoBlock_CreatesNewScope()
	{
		var result = CompileAndExecute(@"
            local x = 10
            do
                local x = 42
            end
            return x
        ");
		// Outer x unchanged.
		Assert.Equal(10.0, result.FirstValue().Number());
	}

	[Fact]
	public void DoBlock_Nested_Works()
	{
		var result = CompileAndExecute(@"
            local x = 0
            do
                local y = 10
                do
                    local z = 32
                    x = y + z
                end
            end
            return x
        ");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Logical operators (and / or)
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void AndOperator_BothTrue_ReturnsSecond()
	{
		var result = CompileAndExecute("return true and 42");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public void AndOperator_FirstFalse_ReturnsFirst()
	{
		var result = CompileAndExecute("return false and 42");
		Assert.Equal(LuaValue.False, result.FirstValue());
	}

	[Fact]
	public void AndOperator_Nil_ReturnsNil()
	{
		var result = CompileAndExecute("return nil and 42");
		result.FirstValue().IsNilValue();
	}

	[Fact]
	public void OrOperator_FirstTrue_ReturnsFirst()
	{
		var result = CompileAndExecute("return 42 or 99");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public void OrOperator_FirstFalse_ReturnsSecond()
	{
		var result = CompileAndExecute("return false or 42");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public void OrOperator_FirstNil_ReturnsSecond()
	{
		var result = CompileAndExecute("return nil or 'default'");
		Assert.Equal("default", result.FirstValue().Str());
	}

	[Fact]
	public void AndOr_ShortCircuit_Combined()
	{
		var result = CompileAndExecute(@"
            local function getA() return false end
            local function getB() return 42 end
            return getA() or getB()
        ");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Length operator (#)
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void Length_String_ReturnsLength()
	{
		var result = CompileAndExecute("return #'hello'");
		Assert.Equal(5.0, result.FirstValue().Number());
	}

	[Fact]
	public void Length_EmptyString_ReturnsZero()
	{
		var result = CompileAndExecute("return #''");
		Assert.Equal(0.0, result.FirstValue().Number());
	}

	[Fact]
	public void Length_TableArray_ReturnsLength()
	{
		var result = CompileAndExecute(@"
            local t = {10, 20, 30}
            return #t
        ");
		Assert.Equal(3.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Vararg (...)
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void Vararg_Function_CollectsExtraArgs()
	{
		var state = new LuaState();
		state.SetGlobal("sum", new LuaCallbackFunction((ctx, args) =>
		{
			double total = 0;
			foreach (var a in args)
				total += a.Number();
			return [new LuaValue(total)];
		}));

		var result = CompileAndExecute("return sum(1, 2, 3, 4)", state.CreateContext());
		Assert.Equal(10.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Multiple assignment
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void MultipleAssignment_TwoVars_Works()
	{
		var result = CompileAndExecute(@"
            local a, b = 10, 32
            return a + b
        ");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public void MultipleAssignment_MoreVarsThanValues_PadsWithNil()
	{
		var result = CompileAndExecute(@"
            local a, b, c = 1, 2
            return a, b, c
        ");
		Assert.Equal(3, result.Length);
		Assert.Equal(1.0, result[0].Number());
		Assert.Equal(2.0, result[1].Number());
		result[2].IsNilValue();
	}

	[Fact]
	public void MultipleAssignment_MoreValuesThanVars_Truncates()
	{
		var result = CompileAndExecute(@"
            local a, b = 1, 2, 3, 4
            return a, b
        ");
		Assert.Equal(2, result.Length);
		Assert.Equal(1.0, result[0].Number());
		Assert.Equal(2.0, result[1].Number());
	}

	[Fact]
	public void MultipleAssignment_CrossSwap()
	{
		var result = CompileAndExecute(@"
            local a, b = 10, 32
            a, b = b, a
            return a, b
        ");
		Assert.Equal(2, result.Length);
		Assert.Equal(32.0, result[0].Number());
		Assert.Equal(10.0, result[1].Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Break in loops
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void Break_WhileLoop_ExitsImmediately()
	{
		var result = CompileAndExecute(@"
            local i = 0
            local sum = 0
            while i < 100 do
                if i == 5 then
                    break
                end
                sum = sum + i
                i = i + 1
            end
            return sum, i
        ");
		// 0 + 1 + 2 + 3 + 4 = 10, i = 5
		Assert.Equal(2, result.Length);
		Assert.Equal(10.0, result[0].Number());
		Assert.Equal(5.0, result[1].Number());
	}

	[Fact]
	public void Break_RepeatLoop_ExitsImmediately()
	{
		var result = CompileAndExecute(@"
            local i = 0
            local sum = 0
            repeat
                if i == 5 then
                    break
                end
                sum = sum + i
                i = i + 1
            until false
            return sum, i
        ");
		Assert.Equal(2, result.Length);
		Assert.Equal(10.0, result[0].Number());
		Assert.Equal(5.0, result[1].Number());
	}

	[Fact]
	public void Break_ForNumeric_ExitsImmediately()
	{
		var result = CompileAndExecute(@"
            local sum = 0
            local last = 0
            for i = 1, 100 do
                if i == 6 then
                    last = i
                    break
                end
                sum = sum + i
            end
            return sum, last
        ");
		// 1 + 2 + 3 + 4 + 5 = 15
		Assert.Equal(2, result.Length);
		Assert.Equal(15.0, result[0].Number());
		Assert.Equal(6.0, result[1].Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Variable shadowing
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void VariableShadowing_InnerOverridesOuter()
	{
		var result = CompileAndExecute(@"
            local x = 10
            local y = 0
            do
                local x = 32
                y = x
            end
            return x, y
        ");
		Assert.Equal(2, result.Length);
		Assert.Equal(10.0, result[0].Number());
		Assert.Equal(32.0, result[1].Number());
	}

	[Fact]
	public void VariableShadowing_FunctionParameter()
	{
		var result = CompileAndExecute(@"
			local x = 10
			local function test(x)
				return x * 2
			end
			return test(32), x
		");
		Assert.Equal(2, result.Length);
		Assert.Equal(64.0, result[0].Number());
		Assert.Equal(10.0, result[1].Number());
	}

	[Fact]
	public void LocalDeclaration_RhsReadsGlobalWithSameName()
	{
		var state = new LuaState();
		state.SetGlobal("require", new LuaValue("outer"));

		var result = state.Execute("local require = require return require");

		Assert.Single(result);
		Assert.Equal("outer", result[0].Str());
	}

	[Fact]
	public void LocalDeclaration_RhsReadsOuterLocalWithSameName()
	{
		var result = CompileAndExecute(@"
			local x = 10
			local y = 0
			do
				local x = x + 1
				y = x
			end
			return x, y
		");

		Assert.Equal(2, result.Length);
		Assert.Equal(10.0, result[0].Number());
		Assert.Equal(11.0, result[1].Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Escape sequences in strings
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void String_NewlineEscape_Works()
	{
		var result = CompileAndExecute("return 'hello\\nworld'");
		Assert.Equal("hello\nworld", result.FirstValue().Str());
	}

	[Fact]
	public void String_TabEscape_Works()
	{
		var result = CompileAndExecute("return 'col1\\tcol2'");
		Assert.Equal("col1\tcol2", result.FirstValue().Str());
	}

	[Fact]
	public void String_BackslashEscape_Works()
	{
		var result = CompileAndExecute("return 'path\\\\to\\\\file'");
		Assert.Equal("path\\to\\file", result.FirstValue().Str());
	}

	[Fact]
	public void String_QuoteEscape_Works()
	{
		var result = CompileAndExecute("return 'it\\'s working'");
		Assert.Equal("it's working", result.FirstValue().Str());
	}

	[Fact]
	public void String_LongBracket_Works()
	{
		var result = CompileAndExecute("return [[hello\nworld]]");
		Assert.Equal("hello\nworld", result.FirstValue().Str());
	}

	// ═══════════════════════════════════════════════════════════════
	// Closures / upvalues
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void Closure_CapturesOuterVariable()
	{
		var result = CompileAndExecute(@"
            local function makeCounter()
                local count = 0
                return function()
                    count = count + 1
                    return count
                end
            end
            local c1 = makeCounter()
            local c2 = makeCounter()
            local r1 = c1()  -- 1 (separate closure)
            local r2 = c1()  -- 1 (separate closure)
            local r3 = c2()  -- 1 (separate closure)
            return r1, r2, r3
        ");
		Assert.Equal(3, result.Length);
		Assert.Equal(1.0, result[0].Number());
		Assert.Equal(2.0, result[1].Number());
		Assert.Equal(1.0, result[2].Number());
	}

	[Fact]
	public void Closure_NestedFunctions_AccessOuterScope()
	{
		var result = CompileAndExecute(@"
            local function makeAdder(base)
                return function(x)
                    return base + x
                end
            end
            local add10 = makeAdder(10)
            local add32 = makeAdder(32)
            return add10(32), add32(10)
        ");
		Assert.Equal(2, result.Length);
		Assert.Equal(42.0, result[0].Number());  // 10 + 32
		Assert.Equal(42.0, result[1].Number());  // 32 + 10
	}

	// ═══════════════════════════════════════════════════════════════
	// Recursion
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void Recursion_Factorial_Works()
	{
		var result = CompileAndExecute(@"
            local function factorial(n)
                if n <= 1 then
                    return 1
                end
                return n * factorial(n - 1)
            end
            return factorial(5)
        ");
		// 5! = 120
		Assert.Equal(120.0, result.FirstValue().Number());
	}

	[Fact]
	public void Recursion_Fibonacci_Works()
	{
		var result = CompileAndExecute(@"
            local function fib(n)
                if n <= 1 then
                    return n
                end
                return fib(n - 1) + fib(n - 2)
            end
            return fib(10)
        ");
		// fib(10) = 55
		Assert.Equal(55.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Await in a loop
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public async Task Await_InLoop_SumsAsyncResults()
	{
		var state = new LuaState();
		state.SetGlobal("asyncValue", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate(async (ctx, args) =>
			{
				await Task.Delay(1);
				return [new LuaValue(args[0].Number())];
			})));

		var result = await CompileAndExecuteAsync(@"
            async function compute()
                local sum = 0
                for i = 1, 5 do
                    sum = sum + await asyncValue(i)
                end
                return sum
            end
            return await compute()
        ", state);

		// 1 + 2 + 3 + 4 + 5 = 15
		Assert.Equal(15.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Error handling in async
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public async Task Await_NonTask_ThrowsRuntimeError()
	{
		await Assert.ThrowsAsync<LuaRuntimeException>(() =>
			CompileAndExecuteAsync(@"
                return await 42
            "));
	}

	// ═══════════════════════════════════════════════════════════════
	// Nested lock + await
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public async Task NestedLock_WithAwait_ReleasesCorrectly()
	{
		var state = new LuaState();
		state.SetGlobal("delayed", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate(async (ctx, args) =>
			{
				await Task.Delay(10);
				return [new LuaValue(99)];
			})));

		var result = await CompileAndExecuteAsync(@"
            local a = {}
            local b = {}
            local x = 0
            lock a do
                lock b do
                    x = await delayed()
                end
            end
            return x
        ", state);

		Assert.Equal(99.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Table edge cases
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void Table_NestedTable_Works()
	{
		var result = CompileAndExecute(@"
            local t = {a = {x = 10, y = 20}, b = {x = 30, y = 40}}
            return t.a.x + t.b.y
        ");
		Assert.Equal(50.0, result.FirstValue().Number());
	}

	[Fact]
	public void Table_IndexWriteThenRead_Works()
	{
		var result = CompileAndExecute(@"
            local t = {}
            t['key'] = 42
            return t.key
        ");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public void Table_MixedArrayAndHash_Works()
	{
		var result = CompileAndExecute(@"
            local t = {10, 20, name = 'test', 30}
            return t[1], t[3], t.name
        ");
		Assert.Equal(3, result.Length);
		Assert.Equal(10.0, result[0].Number());
		Assert.Equal(30.0, result[1].Number());
		Assert.Equal("test", result[2].Str());
	}

	// ═══════════════════════════════════════════════════════════════
	// Comment handling
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void Comments_AreIgnored()
	{
		var result = CompileAndExecute(@"
            -- This is a comment
            local x = 10
            --[[
                multiline comment
                local x = 99  -- this should be ignored
            ]]
            return x  -- returns 10
        ");
		Assert.Equal(10.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Power operator
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void Power_IntegerExponents_Works()
	{
		var result = CompileAndExecute("return 2 ^ 10");
		Assert.Equal(1024.0, result.FirstValue().Number());
	}

	[Fact]
	public void Power_RightAssociative_Works()
	{
		// 2 ^ 3 ^ 2 = 2 ^ (3 ^ 2) = 2 ^ 9 = 512 (right-associative)
		var result = CompileAndExecute("return 2 ^ 3 ^ 2");
		Assert.Equal(512.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Global variables
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public void GlobalVariable_CanBeReadAndWritten()
	{
		var result = CompileAndExecute(@"
            myGlobal = 42
            return myGlobal
        ");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public void GlobalVariable_PersistsAcrossCalls()
	{
		var state = new LuaState();
		var ctx = state.CreateContext();

		AsyncLuaInterpreter.Call(
			AsyncLuaCompiler.Compile(new AsyncLuaParser().Parse("counter = 100"), sourceName: "test"),
			ctx);

		var result = AsyncLuaInterpreter.Call(
			AsyncLuaCompiler.Compile(new AsyncLuaParser().Parse("return counter"), sourceName: "test"),
			ctx);

		Assert.Equal(100.0, result.FirstValue().Number());
	}

	[Fact]
	public void NumericFor_VariableIsScopedToBody()
	{
		var result = CompileAndExecute(@"
			local i = 100
			for i = 1, 3 do end
			return i
		");

		Assert.Equal(100.0, result.FirstValue().Number());
	}

	[Fact]
	public void NumericFor_DoesNotLeakIntoLaterStatements()
	{
		var result = CompileAndExecute(@"
			for i = 1, 3 do end
			return i == nil
		");

		Assert.True(result.FirstValue().ToBoolean());
	}

	[Fact]
	public void GenericFor_VariablesAreScopedToBody()
	{
		var result = new LuaState().LoadDefaultLibraries().Execute(@"
			local v = 7
			for k, v in ipairs({ 10 }) do end
			return v, k
		");

		Assert.Equal(2, result.Length);
		Assert.Equal(7.0, result[0].Number());
		Assert.True(result[1].IsNil);
	}

	[Fact]
	public void Closure_RepeatedUpvalueReference_SharesOneUpvalueSlot()
	{
		var block = new AsyncLuaParser().Parse(@"
			local x = 1
			local function f()
				x = x + 1
				return x
			end
			return f
		");
		var prototype = AsyncLuaCompiler.Compile(block, sourceName: "test");
		var f = prototype.InnerPrototypes[0];

		Assert.Single(f.UpvalueDescriptions);
	}
}
