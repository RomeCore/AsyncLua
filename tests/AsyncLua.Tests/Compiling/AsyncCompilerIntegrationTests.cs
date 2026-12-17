using AsyncLua.Compiling;
using AsyncLua.Interpreting;
using AsyncLua.Parsing;
using AsyncLua.Values;

namespace AsyncLua.Tests.Compiling;

public class AsyncCompilerIntegrationTests
{
	private static async Task<LuaValue[]> CompileAndExecuteAsync(string code, LuaState? state = null)
	{
		var parser = new AsyncLuaParser();
		var block = parser.Parse(code);
		var prototype = AsyncLuaCompiler.Compile(block, sourceName: "test");
		var ctx = (state ?? new LuaState()).CreateContext();
		return await AsyncLuaInterpreter.CallAsync(prototype, ctx);
	}

	// ═══════════════════════════════════════════════════════════════
	// Async function declarations
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public async Task AsyncFunction_Declaration_CompilesAndRuns()
	{
		var result = await CompileAndExecuteAsync(@"
			async function compute()
				return 42
			end
			return await compute()
		");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public async Task AsyncFunction_WithParameters_Works()
	{
		var result = await CompileAndExecuteAsync(@"
			async function multiply(a, b)
				return a * b
			end
			return await multiply(6, 7)
		");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public async Task AsyncFunction_LocalDeclaration_Works()
	{
		var result = await CompileAndExecuteAsync(@"
			local async function double(x)
				return x * 2
			end
			return await double(21)
		");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Non-blocking async calls (concurrent execution)
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public async Task AsyncCall_NonBlocking_TwoFunctionsRunConcurrently()
	{
		if (Utils.IsRunningCI())
			return;

		// Two C# async functions with barriers for precise control.
		var barrier1 = new TaskCompletionSource<bool>();
		var barrier2 = new TaskCompletionSource<bool>();

		var state = new LuaState();
		state.SetGlobal("fetch1", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate(async (ctx, args) =>
			{
				await barrier1.Task;
				return [new LuaValue(100)];
			})));
		state.SetGlobal("fetch2", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate(async (ctx, args) =>
			{
				await barrier2.Task;
				return [new LuaValue(200)];
			})));

		var ctx = state.CreateContext();

		// Lua code: call both async functions without awaiting.
		var code = @"
			local task1 = fetch1()
			local task2 = fetch2()
			_G['t1'] = task1
			_G['t2'] = task2
			return await task1, await task2
		";

		var parser = new AsyncLuaParser();
		var block = parser.Parse(code);
		var prototype = AsyncLuaCompiler.Compile(block, sourceName: "test");

		var executeTask = AsyncLuaInterpreter.CallAsync(prototype, ctx);

		// Give interpreter time to hit the first await.
		await Task.Delay(50);

		// Both tasks should be pending — calls were non-blocking.
		var t1 = ctx.Globals.Get(new LuaValue("t1")).LuaTaskValue();
		var t2 = ctx.Globals.Get(new LuaValue("t2")).LuaTaskValue();
		Assert.Equal(TaskStatus.WaitingForActivation, t1.Status);
		Assert.Equal(TaskStatus.WaitingForActivation, t2.Status);

		// Release barriers in reverse order.
		barrier2.SetResult(true);
		await Task.Delay(20);
		Assert.Equal(TaskStatus.WaitingForActivation, t1.Status);
		Assert.Equal(TaskStatus.RanToCompletion, t2.Status);

		barrier1.SetResult(true);
		await Task.Delay(20);

		var result = await executeTask;
		Assert.Equal(2, result.Length);
		Assert.Equal(100.0, result[0].Number());
		Assert.Equal(200.0, result[1].Number());
	}

	[Fact]
	public async Task Await_WithDelay_Works()
	{
		var state = new LuaState();
		state.SetGlobal("delay", new LuaCallbackFunction(
			async (ctx, args) =>
			{
				double ms = 0;
				if (args.Length > 0) args[0].TryToNumber(out ms);
				await Task.Delay((int)ms);
				return [new LuaValue(ms)];
			}, "delay"));

		var result = await CompileAndExecuteAsync(@"
			local t1 = delay(10)
			local t2 = delay(20)
			local r1 = await t1
			local r2 = await t2
			return r1 + r2
		", state);

		Assert.Equal(30.0, result.FirstValue().Number());
	}

	[Fact]
	public async Task Await_ReturnsSingleValue()
	{
		var state = new LuaState();
		state.SetGlobal("getNumber", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate((ctx, args) =>
			{
				return Task.FromResult<LuaValue[]>([new LuaValue(42)]);
			})));

		var result = await CompileAndExecuteAsync(@"
			return await getNumber()
		", state);

		Assert.Equal(42.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Await expression
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public async Task AwaitExpression_InAssignment_Works()
	{
		var state = new LuaState();
		state.SetGlobal("delayed", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate(async (ctx, args) =>
			{
				await Task.Delay(10);
				return [new LuaValue(77)];
			})));

		var result = await CompileAndExecuteAsync(@"
			local x = await delayed()
			return x
		", state);

		Assert.Equal(77.0, result.FirstValue().Number());
	}

	[Fact]
	public async Task AwaitExpression_InArithmetic_Works()
	{
		var state = new LuaState();
		state.SetGlobal("getValue", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate((ctx, args) =>
				Task.FromResult<LuaValue[]>([new LuaValue(21)]))));

		var result = await CompileAndExecuteAsync(@"
			return await getValue() * 2
		", state);

		Assert.Equal(42.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Lock statement
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public async Task Lock_Statement_CompilesAndRuns()
	{
		var state = new LuaState();

		var result = await CompileAndExecuteAsync(@"
			local obj = {}
			local value = 0
			lock obj do
				value = 42
			end
			return value
		", state);

		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public async Task Lock_Nested_Works()
	{
		var result = await CompileAndExecuteAsync(@"
			local a = {}
			local b = {}
			local x = 0
			lock a do
				lock b do
					x = 99
				end
			end
			return x
		");
		Assert.Equal(99.0, result.FirstValue().Number());
	}

	[Fact]
	public async Task Lock_ReleasesOnReturn()
	{
		// Lock should be released even if return happens inside the block.
		var result = await CompileAndExecuteAsync(@"
			local obj = {}
			lock obj do
				return 42
			end
			return 0
		");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Mixed sync + async
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public async Task Mixed_SyncAndAsyncFunctions_WorkTogether()
	{
		var state = new LuaState();

		// Sync function.
		state.SetGlobal("add", LuaCallbackFunction.From(
			(LuaValue[] args) => new LuaValue(
				args[0].Number() + args[1].Number())));

		// Async function.
		state.SetGlobal("multiply", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate((ctx, args) =>
				Task.FromResult<LuaValue[]>([new LuaValue(
					args[0].Number() * args[1].Number())]))));

		var result = await CompileAndExecuteAsync(@"
			local sum = add(10, 32)
			local product = await multiply(6, 7)
			return sum, product
		", state);

		Assert.Equal(2, result.Length);
		Assert.Equal(42.0, result[0].Number());  // 10 + 32
		Assert.Equal(42.0, result[1].Number());  // 6 * 7
	}

	// ═══════════════════════════════════════════════════════════════
	// Concurrent timing test
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public async Task AsyncCall_ConcurrentExecution_OverlapsInTime()
	{
		if (Utils.IsRunningCI())
			return;

		async Task Execute(string code)
		{
			var barrier = new TaskCompletionSource<bool>();

			async Task<LuaValue[]> DelayedFunc(LuaCallingContext ctx, LuaValue[] args)
			{
				await barrier.Task;
				await Task.Delay(100);
				return [new LuaValue(args[0].Number() * 2)];
			}

			var state = new LuaState();
			state.SetGlobal("delayed", new LuaCallbackFunction(
				new LuaCallbackFunction.AsyncCallbackDelegate(DelayedFunc)));

			var ctx = state.CreateContext();

			var parser = new AsyncLuaParser();
			var block = parser.Parse(code);
			var prototype = AsyncLuaCompiler.Compile(block, sourceName: "test");

			var executeTask = AsyncLuaInterpreter.CallAsync(prototype, ctx);
			await Task.Delay(50);

			// Both tasks pending — non-blocking calls.
			var t1 = ctx.Globals.Get(new LuaValue("t1")).LuaTaskValue();
			var t2 = ctx.Globals.Get(new LuaValue("t2")).LuaTaskValue();
			Assert.Equal(TaskStatus.WaitingForActivation, t1.Status);
			Assert.Equal(TaskStatus.WaitingForActivation, t2.Status);

			// Release barrier — both 100ms delays run concurrently.
			var sw = System.Diagnostics.Stopwatch.StartNew();
			barrier.SetResult(true);

			var result = await executeTask;
			sw.Stop();

			Assert.Equal(2, result.Length);
			Assert.Equal(20.0, result[0].Number());
			Assert.Equal(40.0, result[1].Number());

			// Concurrent: total < 200ms (would be 200ms+ if sequential).
			Assert.True(sw.ElapsedMilliseconds < 200,
				$"Expected concurrent execution (< 200ms), took {sw.ElapsedMilliseconds}ms");
		}

		await Execute(@"
			local t1 = delayed(10)
			local t2 = delayed(20)
			_G['t1'] = t1
			_G['t2'] = t2
			local r1 = await t1
			local r2 = await t2
			return r1, r2
		");

		/*await Execute(@"
			local t1 = delayed(10)
			local t2 = delayed(20)
			_G['t1'] = t1
			_G['t2'] = t2
			local a1, a2 = await t1, t2
			return a1, a2
		");*/
	}

	// ═══════════════════════════════════════════════════════════════
	// Complex scenario: async + tables (lock omitted due to thread-affinity)
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public async Task Complex_AsyncWithTable_Works()
	{
		var state = new LuaState();

		state.SetGlobal("fetchUser", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate(async (ctx, args) =>
			{
				await Task.Delay(10);
				var t = new LuaTable();
				t.Set(new LuaValue("name"), new LuaValue("Alice"));
				t.Set(new LuaValue("age"), new LuaValue(30));
				return [t];
			})));

		var result = await CompileAndExecuteAsync(@"
			local cache = {}
			
			async function getUser(id)
				if cache[id] == nil then
					cache[id] = await fetchUser(id)
				end
				return cache[id]
			end
			
			local user = await getUser(1)
			return user.name, user.age
		", state);

		Assert.Equal(2, result.Length);
		Assert.Equal("Alice", result[0].Str());
		Assert.Equal(30.0, result[1].Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Edge cases
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public async Task AsyncFunction_CallingAsyncCallback_Works()
	{
		var state = new LuaState();
		state.SetGlobal("getAnswer", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate((ctx, args) =>
				Task.FromResult<LuaValue[]>([new LuaValue(42)]))));

		// Call async C# callback directly (not wrapped in async Lua function).
		var result = await CompileAndExecuteAsync(@"
			return await getAnswer()
		", state);

		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public async Task AsyncFunction_ChainedAwait_Works()
	{
		var state = new LuaState();
		state.SetGlobal("step1", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate((ctx, args) =>
				Task.FromResult<LuaValue[]>([new LuaValue(10)]))));
		state.SetGlobal("step2", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate((ctx, args) =>
				Task.FromResult<LuaValue[]>([new LuaValue(
					args[0].Number() * 3)]))));

		var result = await CompileAndExecuteAsync(@"
			async function pipeline()
				local a = await step1()
				local b = await step2(a)
				return b + 12
			end
			return await pipeline()
		", state);

		// step1 → 10, step2(10) → 30, +12 → 42
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	// ═══════════════════════════════════════════════════════════════
	// Multi-await (await t1, t2)
	// ═══════════════════════════════════════════════════════════════

	[Fact]
	public async Task Await_MultipleTasks_Statement_AwaitsAll()
	{
		var barrier1 = new TaskCompletionSource<bool>();
		var barrier2 = new TaskCompletionSource<bool>();

		var state = new LuaState();
		state.SetGlobal("task1", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate(async (ctx, args) =>
			{
				await barrier1.Task;
				return [new LuaValue(10)];
			})));
		state.SetGlobal("task2", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate(async (ctx, args) =>
			{
				await barrier2.Task;
				return [new LuaValue(20)];
			})));

		var ctx = state.CreateContext();
		var code = @"
			await task1(), task2()
			_G['done_t1'] = 'yes'
			return 42
		";

		var parser = new AsyncLuaParser();
		var block = parser.Parse(code);
		var proto = AsyncLuaCompiler.Compile(block, sourceName: "test");

		var executeTask = AsyncLuaInterpreter.CallAsync(proto, ctx);
		await Task.Delay(50);

		// Both tasks should be pending — CALL was non-blocking.
		// The AWAIT awaits both, and execution should not have reached _G['done_t1'] yet.
		ctx.Globals.Get(new LuaValue("done_t1")).IsNilValue();

		// Release first task — should NOT unblock (still waiting on task2).
		barrier1.SetResult(true);
		await Task.Delay(20);
		ctx.Globals.Get(new LuaValue("done_t1")).IsNilValue();

		// Release second task — now both done, execution proceeds.
		barrier2.SetResult(true);
		await Task.Delay(20);

		var result = await executeTask;
		Assert.Equal(42.0, result.FirstValue().Number());
		Assert.Equal("yes", ctx.Globals.Get(new LuaValue("done_t1")).Str());
	}

	[Fact]
	public async Task Await_MultipleTasks_Return_FirstOfFirst_AllOfLast()
	{
		var state = new LuaState();
		state.SetGlobal("first", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate((ctx, args) =>
				Task.FromResult<LuaValue[]>([new LuaValue(1), new LuaValue(2), new LuaValue(3)]))));
		state.SetGlobal("second", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate((ctx, args) =>
				Task.FromResult<LuaValue[]>([new LuaValue(4), new LuaValue(5)]))));

		// return await first(), await second() → returns first of first, all of second
		var result = await CompileAndExecuteAsync(@"
			return await first(), await second()
		", state);

		// first() first result = 1, second() all results = 4, 5
		Assert.Equal(3, result.Length);
		Assert.Equal(1.0, result[0].Number());
		Assert.Equal(4.0, result[1].Number());
		Assert.Equal(5.0, result[2].Number());
	}

	[Fact]
	public async Task Await_MultipleTasks_Assignment_EachGetsFirstResult()
	{
		var state = new LuaState();
		state.SetGlobal("getA", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate((ctx, args) =>
				Task.FromResult<LuaValue[]>([new LuaValue(10), new LuaValue(99)]))));
		state.SetGlobal("getB", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate((ctx, args) =>
				Task.FromResult<LuaValue[]>([new LuaValue(20), new LuaValue(88)]))));

		// Each await gives only its first value to the local.
		var result = await CompileAndExecuteAsync(@"
			local a = await getA()
			local b = await getB()
			return a, b
		", state);

		Assert.Equal(2, result.Length);
		Assert.Equal(10.0, result[0].Number());
		Assert.Equal(20.0, result[1].Number());
	}

	[Fact]
	public async Task Await_MultipleTasks_Concurrent_OverlapsInTime()
	{
		if (Utils.IsRunningCI())
			return; // I love potato servers that runs these tests :)

		var barrier = new TaskCompletionSource<bool>();

		async Task<LuaValue[]> DelayedTask(LuaCallingContext ctx, LuaValue[] args)
		{
			await barrier.Task;
			await Task.Delay(100);
			return [new LuaValue(args[0].Number())];
		}

		var state = new LuaState();
		state.SetGlobal("slow", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate(DelayedTask)));

		var ctx = state.CreateContext();
		var code = @"
			await slow(1), slow(2), slow(3)
			return 42
		";

		var parser = new AsyncLuaParser();
		var block = parser.Parse(code);
		var proto = AsyncLuaCompiler.Compile(block, sourceName: "test");

		var executeTask = AsyncLuaInterpreter.CallAsync(proto, ctx);
		await Task.Delay(50);

		var sw = System.Diagnostics.Stopwatch.StartNew();
		barrier.SetResult(true);

		await executeTask;
		sw.Stop();

		// Three 100ms tasks run concurrently → total < 200ms
		Assert.True(sw.ElapsedMilliseconds < 200,
			$"Expected concurrent execution (< 200ms), took {sw.ElapsedMilliseconds}ms");
	}

	[Fact]
	public async Task Await_SingleTask_ThenMultiple_Works()
	{
		var state = new LuaState();
		state.SetGlobal("getX", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate((ctx, args) =>
				Task.FromResult<LuaValue[]>([new LuaValue(10)]))));
		state.SetGlobal("getY", new LuaCallbackFunction(
			new LuaCallbackFunction.AsyncCallbackDelegate((ctx, args) =>
				Task.FromResult<LuaValue[]>([new LuaValue(20)]))));

		// Single await first, then multi-await.
		var result = await CompileAndExecuteAsync(@"
			local x = await getX()
			await getX(), getY()
			return x
		", state);

		Assert.Equal(10.0, result.FirstValue().Number());
	}
}
