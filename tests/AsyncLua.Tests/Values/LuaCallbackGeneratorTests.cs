using AsyncLua.Values;

namespace AsyncLua.Tests.Values;

/// <summary>
/// Tests for <see cref="LuaCallbackGenerator"/>: building Lua functions out of CLR method groups and delegates.
/// </summary>
public class LuaCallbackGeneratorTests
{
	private static LuaState CreateState()
	{
		var state = new LuaState();
		state.LoadDefaultLibraries();
		return state;
	}

#pragma warning disable CA1812
	private sealed class Calculator
	{
		public int Base { get; init; } = 10;

		public int Add(int a, int b) => a + b;

		public string Greet() => "hi";

		public string Greet(string name) => $"hi, {name}!";

		public int Combine(Calculator other, int value) => Base + other.Base + value;

		public string Describe(object value) => value.GetType().Name;

		public static int Double(int value) => value * 2;

		public static int SumBases(Calculator first, Calculator second) => first.Base + second.Base;
	}
#pragma warning restore CA1812

	[Fact]
	public void Create_Method_IsCallable()
	{
		var state = CreateState();
		var calculator = new Calculator();
		var add = typeof(Calculator).GetMethod(nameof(Calculator.Add))!;
		state.SetGlobal("add", (LuaValue)LuaCallbackGenerator.Create(calculator, add));

		Assert.Equal(7.0, state.Execute("return add(3, 4)").FirstValue().Number());
	}

	[Fact]
	public void Create_Overloads_ResolveByArguments()
	{
		var state = CreateState();
		var methods = typeof(Calculator).GetMethods()
			.Where(method => method.Name == nameof(Calculator.Greet))
			.ToArray();
		state.SetGlobal("greet", (LuaValue)LuaCallbackGenerator.Create(new Calculator(), methods));

		Assert.Equal("hi", state.Execute("return greet()").FirstValue().Str());
		Assert.Equal("hi, Bob!", state.Execute("return greet('Bob')").FirstValue().Str());
	}

	[Fact]
	public void Create_StaticMethod_NeedsNoTarget()
	{
		var state = CreateState();
		var doubled = typeof(Calculator).GetMethod(nameof(Calculator.Double))!;
		state.SetGlobal("double", (LuaValue)LuaCallbackGenerator.Create(null, doubled));

		Assert.Equal(10.0, state.Execute("return double(5)").FirstValue().Number());
	}

	[Fact]
	public void Create_InstanceMethodWithoutTarget_Throws()
	{
		Assert.Throws<ArgumentException>(() =>
			LuaCallbackGenerator.Create(null, typeof(Calculator).GetMethod(nameof(Calculator.Add))!));
	}

	[Fact]
	public void CreateMemberDispatcher_UserDataFirstArgument_IsTheReceiver()
	{
		var state = CreateState();
		var add = typeof(Calculator).GetMethod(nameof(Calculator.Add))!;

		var index = new LuaTable();
		index.Set("add", (LuaValue)LuaCallbackGenerator.CreateMemberDispatcher(null, add));
		var metatable = new LuaTable();
		metatable.Set(LuaMetatableEvent.Index, index);
		var userdata = new LuaUserData(new Calculator(), nameof(Calculator)) { Metatable = metatable };
		state.SetGlobal("c", (LuaValue)userdata);

		// c:add(3, 4) passes c as the first argument; the dispatcher strips it and takes its target.
		Assert.Equal(7.0, state.Execute("return c:add(3, 4)").FirstValue().Number());
		// The dot form with the receiver spelled out works the same way.
		Assert.Equal(7.0, state.Execute("return c.add(c, 3, 4)").FirstValue().Number());
	}

	[Fact]
	public void CreateMemberDispatcher_NoUserDataFirstArgument_FallsBackToTarget()
	{
		var state = CreateState();
		var add = typeof(Calculator).GetMethod(nameof(Calculator.Add))!;
		state.SetGlobal("add", (LuaValue)LuaCallbackGenerator.CreateMemberDispatcher(new Calculator(), add));

		Assert.Equal(7.0, state.Execute("return add(3, 4)").FirstValue().Number());
	}

	[Fact]
	public void CreateMemberDispatcher_UserdataArgument_IsNotSwallowed()
	{
		var state = CreateState();
		var combine = typeof(Calculator).GetMethod(nameof(Calculator.Combine))!;

		var calculator = new Calculator { Base = 10 };
		var index = new LuaTable();
		index.Set("combine", (LuaValue)LuaCallbackGenerator.CreateMemberDispatcher(calculator, combine));
		var metatable = new LuaTable();
		metatable.Set(LuaMetatableEvent.Index, index);

		var receiver = new LuaUserData(calculator, nameof(Calculator)) { Metatable = metatable };
		var other = new LuaUserData(new Calculator { Base = 20 }, nameof(Calculator));
		state.SetGlobal("c", (LuaValue)receiver);
		state.SetGlobal("other", (LuaValue)other);

		// c.combine(other, 5): other fits as a receiver by type, but with it stripped the call does not fit the
		// method - so it stays the first parameter and the receiver is c (captured at the member lookup).
		Assert.Equal(35.0, state.Execute("return c.combine(other, 5)").FirstValue().Number());
		// c:combine(other, 5): the receiver is spelled out and other is the parameter.
		Assert.Equal(35.0, state.Execute("return c:combine(other, 5)").FirstValue().Number());
	}

	[Fact]
	public void CreateMemberDispatcher_StaticMethod_UserdataArgumentIsPassedThrough()
	{
		var state = CreateState();
		var sumBases = typeof(Calculator).GetMethod(nameof(Calculator.SumBases))!;

		var index = new LuaTable();
		index.Set("sumBases", (LuaValue)LuaCallbackGenerator.CreateMemberDispatcher(null, sumBases));
		var metatable = new LuaTable();
		metatable.Set(LuaMetatableEvent.Index, index);

		var first = new LuaUserData(new Calculator { Base = 1 }, nameof(Calculator)) { Metatable = metatable };
		var second = new LuaUserData(new Calculator { Base = 2 }, nameof(Calculator));
		state.SetGlobal("c", (LuaValue)first);
		state.SetGlobal("second", (LuaValue)second);

		// A static method cannot receive a userdata as the receiver: both operands stay arguments.
		Assert.Equal(3.0, state.Execute("return c.sumBases(c, second)").FirstValue().Number());
		Assert.Equal(3.0, state.Execute("return c.sumBases(second, c)").FirstValue().Number());
	}

	[Fact]
	public void CreateMemberDispatcher_ForeignUserdata_BecomesTheArgument()
	{
		var state = CreateState();
		var describe = typeof(Calculator).GetMethod(nameof(Calculator.Describe))!;

		var calculatorInstance = new Calculator();
		var index = new LuaTable();
		index.Set("describe", (LuaValue)LuaCallbackGenerator.CreateMemberDispatcher(calculatorInstance, describe));
		var metatable = new LuaTable();
		metatable.Set(LuaMetatableEvent.Index, index);

		var calculator = new LuaUserData(calculatorInstance, nameof(Calculator)) { Metatable = metatable };
		state.SetGlobal("c", (LuaValue)calculator);
		state.SetGlobal("text", (LuaValue)new LuaUserData("hello"));

		// A string userdata cannot be the receiver of Calculator.Describe, so it becomes the parameter.
		Assert.Equal("String", state.Execute("return c.describe(text)").FirstValue().Str());
	}

	[Fact]
	public void CreateMemberDispatcher_NoMatchWithUserdataFirstArgument_HintsColonCall()
	{
		var state = CreateState();
		var add = typeof(Calculator).GetMethod(nameof(Calculator.Add))!;

		var index = new LuaTable();
		index.Set("add", (LuaValue)LuaCallbackGenerator.CreateMemberDispatcher(null, add));
		var metatable = new LuaTable();
		metatable.Set(LuaMetatableEvent.Index, index);

		var first = new LuaUserData(new Calculator(), nameof(Calculator)) { Metatable = metatable };
		var second = new LuaUserData(new Calculator(), nameof(Calculator));
		state.SetGlobal("c", (LuaValue)first);
		state.SetGlobal("other", (LuaValue)second);

		var exception = Assert.Throws<LuaRuntimeException>(() => state.Execute("return c:add(other)"));
		Assert.Contains("No matching overload", exception.Message);
		Assert.Contains("obj:method", exception.Message);
	}

	[Fact]
	public void Create_Delegate_IsCallableFunction()
	{
		var state = CreateState();
		Func<int, int> doubler = value => value * 2;
		state.SetGlobal("f", (LuaValue)LuaCallbackGenerator.Create(doubler));

		Assert.Equal("function", state.Execute("return type(f)").FirstValue().Str());
		Assert.Equal(8.0, state.Execute("return f(4)").FirstValue().Number());
	}

	[Fact]
	public void Create_MulticastDelegate_InvokesAllHandlers()
	{
		var state = CreateState();
		var calls = new List<int>();
		Action<int> first = value => calls.Add(value);
		Action<int> second = value => calls.Add(value * 10);
		state.SetGlobal("both", (LuaValue)LuaCallbackGenerator.Create((Action<int>)Delegate.Combine(first, second)!));

		state.Execute("both(3)");
		Assert.Equal([3, 30], calls);
	}

	[Fact]
	public async Task Create_AsyncDelegate_IsAwaitable()
	{
		var state = CreateState();
		Func<int, Task<int>> doubler = value => Task.FromResult(value * 2);
		state.SetGlobal("f", (LuaValue)LuaCallbackGenerator.Create(doubler));

		var result = await state.ExecuteAsync("return await f(21)");
		Assert.Equal(42.0, result.FirstValue().Number());
	}
}
