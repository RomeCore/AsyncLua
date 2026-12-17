using Xunit;

namespace AsyncLua.Tests.Integration;

/// <summary>
/// Regression tests for table constructors large enough to exhaust the register file
/// when the compiler kept every field's temporaries live for the whole constructor.
/// </summary>
public class LargeTableConstructorTests
{
	private static LuaState CreateState() => new LuaState().LoadDefaultLibraries();

	[Fact]
	public void LargeArrayConstructor_1000Elements_CompilesAndRuns()
	{
		var state = CreateState();
		var elements = string.Join(", ", Enumerable.Range(1, 1000));
		state.Execute("local t = {" + elements + "}\n" +
			"assert(#t == 1000)\n" +
			"assert(t[1] == 1)\n" +
			"assert(t[500] == 500)\n" +
			"assert(t[1000] == 1000)");
	}

	[Fact]
	public void LargeNamedConstructor_1000Fields_CompilesAndRuns()
	{
		var state = CreateState();
		var fields = string.Join(", ", Enumerable.Range(1, 1000).Select(i => $"k{i} = {i}"));
		state.Execute("local t = {" + fields + "}\n" +
			"assert(t.k1 == 1)\n" +
			"assert(t.k500 == 500)\n" +
			"assert(t.k1000 == 1000)");
	}

	[Fact]
	public void LargeMixedConstructor_CompilesAndRuns()
	{
		var state = CreateState();
		var fields = string.Join(", ", Enumerable.Range(1, 300).Select(i => $"{i}, k{i} = \"v{i}\""));
		state.Execute("local t = {" + fields + "}\n" +
			"assert(t[1] == 1)\n" +
			"assert(t[300] == 300)\n" +
			"assert(t.k1 == \"v1\")\n" +
			"assert(t.k300 == \"v300\")");
	}

	[Fact]
	public void NestedTableConstructors_20LevelsDeep_CompilesAndRuns()
	{
		const int depth = 20;
		var state = CreateState();
		var code = "local t = ";
		for (int i = 0; i < depth; i++)
			code += $"{{ v = {i}, n = ";
		code += "nil";
		for (int i = depth - 1; i >= 0; i--)
			code += $", tag = \"t{i}\" }}";
		code += "\n" +
			"local node = t\n" +
			$"for i = 0, {depth - 1} do\n" +
			"\tassert(node.v == i)\n" +
			"\tassert(node.tag == 't' .. i)\n" +
			"\tnode = node.n\n" +
			"end\n" +
			"assert(node == nil)";
		state.Execute(code);
	}

	[Fact]
	public void NestedTableConstructors_20TablesOf100_CompilesAndRuns()
	{
		const int tables = 20;
		const int fields = 100;
		var state = CreateState();
		var inner = string.Join(", ", Enumerable.Range(1, fields));
		var outer = string.Join(", ", Enumerable.Range(1, tables).Select(i => ("{" + inner + "}")));
		state.Execute("local t = {" + outer + "}\n" +
			$"assert(#t == {tables})\n" +
			$"for i = 1, {tables} do\n" +
			$"\tassert(#t[i] == {fields})\n" +
			$"\tassert(t[i][1] == 1)\n" +
			$"\tassert(t[i][{fields}] == {fields})\n" +
			"end");
	}

	[Fact]
	public void LargeConstructor_InsideFunctionWithOtherLocals_KeepsRegistersIntact()
	{
		var state = CreateState();
		var elements = string.Join(", ", Enumerable.Range(1, 500).Select(i => i.ToString()));
		state.Execute("local function build(offset)\n" +
			"\tlocal tag = \"tag\"\n" +
			"\tlocal t = {" + elements + "}\n" +
			"\treturn tag, t[1] + offset, t[500] + offset\n" +
			"end\n" +
			"local tag, first, last = build(10)\n" +
			"assert(tag == \"tag\")\n" +
			"assert(first == 11)\n" +
			"assert(last == 510)");
	}
}
