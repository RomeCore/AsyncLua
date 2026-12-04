using AsyncLua.Values;

namespace AsyncLua.Tests.Integration;

/// <summary>
/// A global is a field of the globals table, so <c>__index</c> and <c>__newindex</c> on that table are
/// consulted exactly like they are for any other table. That is what lets a host keep the global values
/// in a separate table and still have them readable and writable as plain globals.
/// </summary>
public class MetatableGlobalAccessTests
{
	private static LuaState CreateState() => new LuaState().LoadDefaultLibraries();

	private static LuaValue Run(string code) => CreateState().Execute(code)[0];

	[Fact]
	public void MissingGlobal_IsResolvedThroughIndex()
	{
		Assert.Equal(42.0, Assert.IsType<LuaNumber>(Run(
			"local mt = { __index = function(t, k) if k == 'nope' then return 42 end end } " +
			"setmetatable(_G, mt) " +
			"return nope")).Value);
	}

	[Fact]
	public void MissingGlobal_IsResolvedThroughAnIndexTable()
	{
		Assert.Equal("served", Assert.IsType<LuaString>(Run(
			"local source = { nope = 'served' } " +
			"setmetatable(_G, { __index = source }) " +
			"return nope")).Value);
	}

	[Fact]
	public void NewGlobal_IsWrittenThroughNewIndex()
	{
		var result = CreateState().Execute(
			"local sink = {} " +
			"setmetatable(_G, { __newindex = function(t, k, v) sink[k] = v end }) " +
			"fresh = 42 " +
			"return sink.fresh, rawget(_G, 'fresh')");

		Assert.Equal(42.0, Assert.IsType<LuaNumber>(result[0]).Value);
		Assert.Same(LuaNil.Instance, result[1]);
	}

	[Fact]
	public void ExistingGlobal_IsWrittenRawWithoutNewIndex()
	{
		var state = CreateState();
		state.Globals.Set("marker", new LuaNumber(1));

		state.Execute(
			"setmetatable(_G, { __newindex = function() error('__newindex must not fire for an existing key') end }) " +
			"marker = 2");

		Assert.Equal(2.0, Assert.IsType<LuaNumber>(state.Globals.Get("marker")).Value);
	}

	[Fact]
	public void GlobalAssignment_StillHonoursAnExplicitEnvironment()
	{
		// Replacing _ENV moves the target table; the metatable rules follow the table that is actually used.
		Assert.Equal(14.0, Assert.IsType<LuaNumber>(Run(
			"local mt = { __newindex = function(t, k, v) rawset(t, k, v * 2) end, __index = _G } " +
			"_ENV = setmetatable({}, mt) " +
			"fresh = 7 " +
			"return fresh")).Value);
	}
}
