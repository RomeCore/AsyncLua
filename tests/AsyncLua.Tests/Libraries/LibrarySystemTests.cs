using AsyncLua.Libraries;
using AsyncLua.Values;

namespace AsyncLua.Tests.Libraries;

/// <summary>
/// Tests for the <see cref="LuaLibrary"/> base classes and <see cref="LuaState.LoadDefaultLibraries"/>.
/// </summary>
public class LibrarySystemTests
{
	// ── Loading ────────────────────────────────────────────────────

	[Fact]
	public void LoadDefaultLibraries_AllAvailable()
	{
		var state = new LuaState();
		state.LoadDefaultLibraries();

		// Global functions
		Assert.NotEqual(LuaValue.Nil, state.GetGlobal("print"));
		Assert.NotEqual(LuaValue.Nil, state.GetGlobal("type"));
		Assert.NotEqual(LuaValue.Nil, state.GetGlobal("tostring"));
		Assert.NotEqual(LuaValue.Nil, state.GetGlobal("tonumber"));
		Assert.NotEqual(LuaValue.Nil, state.GetGlobal("error"));
		Assert.NotEqual(LuaValue.Nil, state.GetGlobal("assert"));
		Assert.NotEqual(LuaValue.Nil, state.GetGlobal("ipairs"));
		Assert.NotEqual(LuaValue.Nil, state.GetGlobal("pairs"));
		Assert.NotEqual(LuaValue.Nil, state.GetGlobal("next"));
		Assert.NotEqual(LuaValue.Nil, state.GetGlobal("select"));
	}

	[Fact]
	public void LoadDefaultLibraries_MathTableExists()
	{
		var state = new LuaState();
		state.LoadDefaultLibraries();
		var math = state.GetGlobal("math");
		math.Table();
	}

	[Fact]
	public void LoadDefaultLibraries_StringTableExists()
	{
		var state = new LuaState();
		state.LoadDefaultLibraries();
		var str = state.GetGlobal("string");
		str.Table();
	}

	[Fact]
	public void LoadDefaultLibraries_TableModuleExists()
	{
		var state = new LuaState();
		state.LoadDefaultLibraries();
		var table = state.GetGlobal("table");
		table.Table();
	}

	[Fact]
	public void LoadDefaultLibraries_CoroutineTableExists()
	{
		var state = new LuaState();
		state.LoadDefaultLibraries();
		var coroutine = state.GetGlobal("coroutine");
		coroutine.Table();
	}

	[Fact]
	public void StateWithoutLibraries_GlobalTableIsEmpty()
	{
		var state = new LuaState();
		// Only _G should exist.
		var print = state.GetGlobal("print");
		print.IsNilValue();
	}

	// ── Fluent chaining ────────────────────────────────────────────

	[Fact]
	public void LoadLibrary_Extension_ReturnsSameState()
	{
		var state = new LuaState();
		var result = state.LoadLibrary(new MathLibrary());
		Assert.Same(state, result);
	}

	[Fact]
	public void LoadLibraries_Multiple_Chains()
	{
		var state = new LuaState()
			.LoadLibrary(new MathLibrary())
			.LoadLibrary(new StringLibrary());
		state.GetGlobal("math").Table();
		state.GetGlobal("string").Table();
	}

	// ── Custom library ─────────────────────────────────────────────

	private sealed class TestLibrary : LuaTableBaseLibrary
	{
		public override string Namespace => "testlib";
		protected override void PopulateTable(LuaState state, LuaTable table)
		{
			table.Set(new LuaValue("greet"), new LuaCallbackFunction(
				(ctx, args) => [new LuaValue("Hello, " + args[0])],
				"testlib.greet"));
			table.Set(new LuaValue("answer"), new LuaValue(42));
		}
	}

	[Fact]
	public void CustomLibrary_Works()
	{
		var state = new LuaState();
		state.LoadLibrary(new TestLibrary());
		var result = state.Execute("return testlib.greet('World'), testlib.answer");
		Assert.Equal("Hello, World", result[0].Str());
		Assert.Equal(42.0, result[1].Number());
	}

	private sealed class GlobalTestLibrary : LuaGlobalBaseLibrary
	{
		protected override void PopulateTable(LuaState state, LuaTable table)
		{
			state.SetGlobal("myVersion", new LuaCallbackFunction(
				(ctx, args) => [new LuaValue("1.0")], "myVersion"));
		}
	}

	[Fact]
	public void CustomGlobalLibrary_Works()
	{
		var state = new LuaState();
		state.LoadLibrary(new GlobalTestLibrary());
		var result = state.Execute("return myVersion()");
		Assert.Equal("1.0", result.FirstValue().Str());
	}
}
