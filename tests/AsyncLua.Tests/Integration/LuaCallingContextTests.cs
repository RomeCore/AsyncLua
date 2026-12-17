using AsyncLua.Values;

namespace AsyncLua.Tests;

/// <summary>
/// Tests for manually driving a <see cref="LuaCallingContext"/>: compiling and executing code in
/// the context's own environment, and invoking functions through it.
/// </summary>
public class LuaCallingContextTests
{
	[Fact]
	public void Execute_RunsCodeInContextEnvironment()
	{
		var state = new LuaState();
		var environment = new LuaTable();
		environment.Set("seeded", new LuaValue(41));
		var context = state.CreateContext(environment);

		var result = context.Execute("return seeded + 1");

		Assert.Equal(42d, result.FirstValue().Number());
	}

	[Fact]
	public void Execute_AssignsIntoContextGlobals()
	{
		var context = new LuaState().CreateContext();

		context.Execute("answer = 7");

		Assert.True(context.Globals.ContainsKey(new LuaValue("answer")));
		Assert.Equal(7d, context.Globals.Get("answer").TryToNumber()!.Value);
	}

	[Fact]
	public async Task ExecuteAsync_RunsAwaitCode()
	{
		var context = new LuaState().CreateContext();

		var result = await context.ExecuteAsync(@"
			async function compute() return 5 end
			return await compute()");

		Assert.Equal(5d, result.FirstValue().Number());
	}

	[Fact]
	public void Compile_ReturnsCodeBoundToTheSameContext()
	{
		var context = new LuaState().CreateContext();

		var compiled = context.Compile("return 1 + 2");

		Assert.Same(context, compiled.Context);
		Assert.Equal(3d, compiled.Execute().FirstValue().Number());
	}

	[Fact]
	public void Call_InvokesFunctionWithArguments()
	{
		var context = new LuaState().CreateContext();
		context.Execute("function add(a, b) return a + b end");
		var function = context.Globals.Get("add").Function();

		var result = context.Call(function, new LuaValue(20), new LuaValue(22));

		Assert.Equal(42d, result.FirstValue().Number());
	}

	[Fact]
	public async Task CallAsync_InvokesAsyncFunction()
	{
		var context = new LuaState().CreateContext();
		context.Execute("async function compute() return 99 end");
		var function = context.Globals.Get("compute").Function();

		var result = await context.CallAsync(function);

		Assert.Equal(99d, result.FirstValue().Number());
	}

	[Fact]
	public void Compile_NullCode_Throws()
	{
		var context = new LuaState().CreateContext();

		Assert.Throws<ArgumentNullException>(() => context.Compile(null!));
	}
}
