using AsyncLua.Values;

namespace AsyncLua.Tests.Values;

/// <summary>
/// Tests for static type objects (<see cref="UserDataMetatableGenerator.CreateStaticObject"/>), constructors through
/// <c>__call</c> and <see cref="LuaStaticAttribute"/>.
/// </summary>
public class UserDataMetatableGeneratorStaticTests
{
	private static LuaState CreateState()
	{
		var state = new LuaState();
		state.LoadDefaultLibraries();
		return state;
	}

	// ── Helper types ─────────────────────────────────────────────────────

#pragma warning disable CA1812
	private sealed class Vec2
	{
		public Vec2()
		{
		}

		public Vec2(double x) => X = Y = x;

		public Vec2(double x, double y)
		{
			X = x;
			Y = y;
		}

		public double X { get; }

		public double Y { get; }

		public static int Count { get; set; }

		[LuaStatic(LuaStaticSurface.Static)]
		public static Vec2 Unit { get; } = new(1, 1);

		public static string Kind => "vector";

		public static string Both() => "both";

		[LuaStatic(LuaStaticSurface.Static)]
		public static string StaticOnly() => "type-only";

		public static Vec2 FromValue(double value) => new(value);

		public static string DescribeType(Type type) => type.Name;

		public double Length() => Math.Sqrt(X * X + Y * Y);

		public override string ToString() => $"Vec2({X}, {Y})";
	}

	private static class MathLike
	{
		public static int Twice(int value) => value * 2;
	}

	private sealed class BadStatic
	{
		[LuaStatic(LuaStaticSurface.Static)]
		public string InstanceMember => "nope";
	}
#pragma warning restore CA1812

	// ── Static object: static members ────────────────────────────────────

	[Fact]
	public void StaticObject_ExposesStaticMembers()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterStaticObject(state, "Vec2", typeof(Vec2));

		Assert.Equal(4.0, state.Execute("return Vec2.FromValue(4).X").FirstValue().Number());
		Assert.Equal("vector", state.Execute("return Vec2.Kind").FirstValue().Str());
		Assert.Equal("both", state.Execute("return Vec2.Both()").FirstValue().Str());
		Assert.Equal("Vec2", state.Execute("return Vec2.DescribeType(Vec2)").FirstValue().Str());
	}

	[Fact]
	public void StaticObject_StaticProperty_IsWritable()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterStaticObject(state, "Vec2", typeof(Vec2));

		state.Execute("Vec2.Count = 5");
		Assert.Equal(5, Vec2.Count);
		Assert.Equal(5.0, state.Execute("return Vec2.Count").FirstValue().Number());

		Vec2.Count = 0;
	}

	// ── Constructors through __call ──────────────────────────────────────

	[Fact]
	public void StaticObject_Constructors_ResolveOverloads()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterStaticObject(state, "Vec2", typeof(Vec2));

		Assert.Equal("Vec2(0, 0)", state.Execute("return tostring(Vec2())").FirstValue().Str());
		Assert.Equal("Vec2(3, 3)", state.Execute("return tostring(Vec2(3))").FirstValue().Str());
		Assert.Equal("Vec2(3, 4)", state.Execute("return tostring(Vec2(3, 4))").FirstValue().Str());
		Assert.Equal(5.0, state.Execute("return Vec2(3, 4):Length()").FirstValue().Number());
	}

	[Fact]
	public void StaticObject_ConstructorMismatch_Throws()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterStaticObject(state, "Vec2", typeof(Vec2));

		var exception = Assert.Throws<LuaRuntimeException>(() => state.Execute("return Vec2('a', 'b', 'c')"));
		Assert.Contains("No matching constructor", exception.Message);
	}

	[Fact]
	public void StaticObject_NoConstructor_ReportsIt()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterStaticObject(state, "MathLike", typeof(MathLike));

		Assert.Equal(6.0, state.Execute("return MathLike.Twice(3)").FirstValue().Number());

		var exception = Assert.Throws<LuaRuntimeException>(() => state.Execute("return MathLike()"));
		Assert.Contains("has no public constructor", exception.Message);
	}

	// ── [LuaStatic] surfaces ─────────────────────────────────────────────

	[Fact]
	public void StaticAttribute_HidesStaticOnlyMemberFromInstances()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "v", new Vec2(1, 2));
		UserDataMetatableGenerator.RegisterStaticObject(state, "Vec2", typeof(Vec2));

		// Static-only members: on the type, not on the instance.
		Assert.Equal("type-only", state.Execute("return Vec2.StaticOnly()").FirstValue().Str());
		Assert.Equal("Vec2(1, 1)", state.Execute("return tostring(Vec2.Unit)").FirstValue().Str());
		Assert.True(state.Execute("return v.StaticOnly == nil").FirstValue().Bool());
		Assert.True(state.Execute("return v.Unit == nil").FirstValue().Bool());

		// Both (unmarked and explicit): on the type and on the instance.
		Assert.Equal("both", state.Execute("return Vec2.Both()").FirstValue().Str());
		Assert.Equal("both", state.Execute("return v.Both()").FirstValue().Str());
		Assert.Equal("vector", state.Execute("return Vec2.Kind").FirstValue().Str());
		Assert.Equal("vector", state.Execute("return v.Kind").FirstValue().Str());
	}

	[Fact]
	public void StaticAttribute_OnInstanceMember_Throws()
	{
		var exception = Assert.Throws<InvalidOperationException>(() =>
			UserDataMetatableGenerator.CreateMetatable(typeof(BadStatic)));
		Assert.Contains("static members only", exception.Message);
	}

	// ── Type object identity and presentation ────────────────────────────

	[Fact]
	public void StaticObject_ToStringAndProtectedMetatable()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterStaticObject(state, "Vec2", typeof(Vec2));

		Assert.Equal($"type:{typeof(Vec2).FullName}", state.Execute("return tostring(Vec2)").FirstValue().Str());

		var exception = Assert.Throws<LuaRuntimeException>(() => state.Execute("setmetatable(Vec2, {})"));
		Assert.Contains("protected", exception.Message);
	}

	[Fact]
	public void ToLuaValue_Type_ReturnsStaticObject()
	{
		var value = LuaValueConverter.ToLuaValue(typeof(Vec2));
		var userData = value.UserData();
		Assert.Same(typeof(Vec2), userData.Target);
		Assert.Same(UserDataMetatableGenerator.GetOrCreate(typeof(Vec2), isStatic: true), userData.Metatable);

		var state = CreateState();
		state.SetGlobal("Vec2", value);
		Assert.Equal(2.0, state.Execute("return Vec2(2).X").FirstValue().Number());
	}

	[Fact]
	public void GetOrCreate_UserDataWrappingType_ReturnsStaticMetatable()
	{
		var userData = new LuaUserData(typeof(Vec2), "Vec2");

		Assert.Same(UserDataMetatableGenerator.GetOrCreate(typeof(Vec2), isStatic: true),
			UserDataMetatableGenerator.GetOrCreate(userData));
	}

	[Fact]
	public void StaticObject_IsCached_SeparatelyFromInstanceMetatable()
	{
		var first = UserDataMetatableGenerator.CreateStaticObject(typeof(Vec2));
		var second = UserDataMetatableGenerator.CreateStaticObject(typeof(Vec2));
		Assert.Same(first, second);

		var instanceMetatable = UserDataMetatableGenerator.GetOrCreate(typeof(Vec2));
		var staticMetatable = UserDataMetatableGenerator.GetOrCreate(typeof(Vec2), isStatic: true);
		Assert.NotSame(instanceMetatable, staticMetatable);

		UserDataMetatableGenerator.ClearCache();
		Assert.NotSame(staticMetatable, UserDataMetatableGenerator.GetOrCreate(typeof(Vec2), isStatic: true));
		Assert.NotSame(first, UserDataMetatableGenerator.CreateStaticObject(typeof(Vec2)));
	}
}
