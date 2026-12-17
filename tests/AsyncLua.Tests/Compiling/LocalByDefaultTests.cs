using AsyncLua.Values;

namespace AsyncLua.Tests.Compiling;

/// <summary>
/// <c>IsLocalByDefault</c> turns a bare assignment into a declaration, which must not capture an assignment to a
/// local that already exists in an enclosing scope.
/// </summary>
public class LocalByDefaultTests
{
	private static LuaState CreateState()
	{
		var state = new LuaState();
		state.CompilerSettings.IsLocalByDefault = true;
		return state.LoadDefaultLibraries();
	}

	private static LuaValue Run(string code) => CreateState().Execute(code)[0];

	[Fact]
	public void AssignmentToAnOuterLocal_UpdatesThatLocal()
	{
		Assert.Equal(1.0, Run(
			"local n = 0 " +
			"n = n + 1 " +
			"return n").Number());
	}

	[Fact]
	public void AssignmentInsideALoop_UpdatesTheOuterLocal()
	{
		Assert.Equal(3.0, Run(
			"local n = 0 " +
			"for i = 1, 3 do n = n + 1 end " +
			"return n").Number());
	}

	[Fact]
	public void BareAssignment_DoesNotReachTheGlobalsTable()
	{
		var state = CreateState();
		state.Execute("x = 42");

		Assert.Equal(LuaValue.Nil, state.Globals.Get("x"));
	}

	[Fact]
	public void AssignmentInsideANestedFunction_UpdatesTheEnclosingLocal()
	{
		Assert.Equal(2.0, Run(
			"local count = 0 " +
			"local function tick() count = count + 1 end " +
			"tick() tick() " +
			"return count").Number());
	}

	[Fact]
	public void AssignmentInsideATwiceNestedFunction_UpdatesTheOutermostLocal()
	{
		Assert.Equal(2.0, Run(
			"local n = 0 " +
			"local function outer() " +
			"  local function inner() n = n + 1 end " +
			"  inner() inner() " +
			"end " +
			"outer() " +
			"return n").Number());
	}

	[Fact]
	public void ExplicitLocalInANestedFunction_StillShadowsTheEnclosingLocal()
	{
		var result = CreateState().Execute(
			"local count = 0 " +
			"local function tick() local count = 5 count = count + 1 return count end " +
			"return tick(), count");

		Assert.Equal(6.0, result[0].Number());
		Assert.Equal(0.0, result[1].Number());
	}

	[Fact]
	public void FunctionDeclaration_IsLocal()
	{
		var state = CreateState();
		state.Execute("function helper() return 1 end");

		Assert.Equal(LuaValue.Nil, state.Globals.Get("helper"));
	}
}
