using AsyncLua.Values;

namespace AsyncLua.Tests.Values;

/// <summary>
/// Deep and shallow cloning after a metatable became an ordinary table: a metatable may now point back at the
/// value it belongs to, and one table may be reachable through several paths, so the clone has to keep the
/// graph's shape without walking a cycle forever.
/// </summary>
public class LuaValueCloneTests
{
	[Fact]
	public void DeepClone_SelfReferentialTable_PointsAtItsClone()
	{
		var table = new LuaTable();
		table.Set("self", table);

		var clone = table.DeepClone();

		Assert.NotSame(table, clone);
		Assert.Equal(new LuaValue(clone), clone.Get("self"));
	}

	[Fact]
	public void DeepClone_MetatablePointingBackAtItsValue_DoesNotRecurse()
	{
		// The cycle the old _G skip in DeepClone used to paper over.
		var metatable = new LuaTable();
		var value = new LuaTable { Metatable = metatable };
		metatable.Set(LuaMetatableEvent.Name, new LuaValue("owner"));
		metatable.Set("owner", value);

		var clone = value.DeepClone();

		Assert.NotSame(value, clone);
		Assert.NotNull(clone.Metatable);
		Assert.Equal(new LuaValue(clone), clone.Metatable.Get("owner"));
		Assert.Equal("owner", clone.Metatable.Get(LuaMetatableEvent.Name).Str());
	}

	[Fact]
	public void DeepClone_SharedNestedTable_StaysShared()
	{
		var shared = new LuaTable();
		var root = new LuaTable();
		root.Set("a", shared);
		root.Set("b", shared);

		var clone = root.DeepClone();

		Assert.NotEqual(new LuaValue(shared), clone.Get("a"));
		Assert.Equal(clone.Get("a"), clone.Get("b"));
	}

	[Fact]
	public void ShallowClone_KeepsTheSameMetatable()
	{
		var metatable = new LuaTable();
		var table = new LuaTable { Metatable = metatable };

		Assert.Same(metatable, table.ShallowClone().Metatable);
	}

	[Fact]
	public void DeepClone_CopiesTheMetatable()
	{
		// Pinned as it is: the clone gets its own metatable, so getmetatable(clone) is not getmetatable(original).
		// Share it instead if a metatable is to be treated as a class rather than as part of the value.
		var metatable = new LuaTable();
		var table = new LuaTable { Metatable = metatable };

		var clone = table.DeepClone();

		Assert.NotSame(metatable, clone.Metatable);
	}

	[Fact]
	public void DeepClone_EqualLiterals_StayEqualValues()
	{
		// Literals are inline and immutable: cloning copies the value itself, with no metatable to carry over.
		var first = new LuaValue("x");
		var second = new LuaValue("x");
		var table = new LuaTable();
		table.Set(1, first);
		table.Set(2, second);

		var clone = table.DeepClone();

		Assert.Equal(clone.Get(1), clone.Get(2));
		Assert.Equal("x", clone.Get(1).Str());
	}

}
