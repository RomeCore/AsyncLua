using Xunit;

namespace AsyncLua.Tests.Integration;

/// <summary>
/// Regression tests for a numeric for loop whose body contains no statements.
/// </summary>
public class EmptyForBodyTests
{
	private static LuaState CreateState() => new LuaState().LoadDefaultLibraries();

	[Fact]
	public void EmptyNumericForBody_TopLevel_RunsToCompletion()
	{
		var state = CreateState();
		state.Execute("""
			local reached = true
			for i = 1, 10 do
			end
			assert(reached)
		""");
	}

	[Fact]
	public void EmptyNumericForBody_InsideFunction_RunsToCompletion()
	{
		var state = CreateState();
		state.Execute("""
			local reached = false
			local function f()
				for i = 1, 10 do
				end
				reached = true
			end
			f()
			assert(reached)
		""");
	}

	[Fact]
	public void EmptyNumericForBody_LastStatementOfFunction_RunsToCompletion()
	{
		var state = CreateState();
		state.Execute("""
			local function f()
				for i = 1, 10 do
				end
			end
			f()
		""");
	}

	[Fact]
	public async Task EmptyNumericForBody_InsideFunction_AsyncExecute_RunsToCompletion()
	{
		var state = CreateState();
		var results = await state.ExecuteAsync("""
			local function f()
				for i = 1, 10 do
				end
			end
			f()
			return 42
		""");
		Assert.Equal(42.0, results.FirstValue().Number());
	}

	[Fact]
	public void EmptyNumericForBody_WithStep_InsideFunction_RunsToCompletion()
	{
		var state = CreateState();
		state.Execute("""
			local reached = false
			local function f()
				for i = 1, 10, 2 do
				end
				reached = true
			end
			f()
			assert(reached)
		""");
	}
}
