using AsyncLua.Values;

namespace AsyncLua.Tests.Values;

/// <summary>
/// Tests for the explicit metamethod declarations of <see cref="UserDataMetatableGenerator"/>:
/// <see cref="LuaMetamethodAttribute"/> members and static C# operators resolved to Lua events.
/// </summary>
public class UserDataMetatableGeneratorMetamethodTests
{
	private static LuaState CreateState()
	{
		var state = new LuaState();
		state.LoadDefaultLibraries();
		return state;
	}

	// ── Helper types ─────────────────────────────────────────────────────

#pragma warning disable CA1812
	private sealed class Tagged
	{
		public Tagged(string id) => Id = id;

		public string Id { get; }

		[LuaMetamethod("__eq")]
		public bool SameTag(object? other) => other is Tagged tagged && tagged.Id == Id;

		[LuaMetamethod("__tostring")]
		public string Describe() => $"Tagged:{Id}";

		public override string ToString() => "WRONG";
	}

	private sealed class StaticMetamethod
	{
		public StaticMetamethod(int value) => Value = value;

		public int Value { get; }

		[LuaMetamethod("__eq")]
		public static bool SameValue(StaticMetamethod? left, StaticMetamethod? right) =>
			left is not null && right is not null && left.Value == right.Value;

		public override bool Equals(object? obj) => obj is StaticMetamethod other && SameValue(this, other);

		public override int GetHashCode() => Value;
	}

	private sealed class AttributedLength
	{
		public int Count => 3;

		[LuaMetamethod("__len")]
		public int LengthFromAttribute() => 7;
	}

	private sealed class OpNumber
	{
		public OpNumber(int value) => Value = value;

		public int Value { get; }

		public static bool operator ==(OpNumber? left, OpNumber? right) =>
			left is null ? right is null : right is not null && left.Value == right.Value;

		public static bool operator !=(OpNumber? left, OpNumber? right) => !(left == right);

		public static bool operator <(OpNumber? left, OpNumber? right) =>
			(left?.Value ?? int.MinValue) < (right?.Value ?? int.MinValue);

		public static bool operator >(OpNumber? left, OpNumber? right) => right < left;

		public static OpNumber operator +(OpNumber left, OpNumber right) =>
			new(left.Value + right.Value);

		public static OpNumber operator -(OpNumber value) => new(-value.Value);

		public override bool Equals(object? obj) => obj is OpNumber other && this == other;

		public override int GetHashCode() => Value;
	}

	private sealed class AttributeBeatsOperator
	{
		public AttributeBeatsOperator(int value) => Value = value;

		public int Value { get; }

		[LuaMetamethod("__eq")]
		public bool AlwaysEqual(object? other) => true;

		public static bool operator ==(AttributeBeatsOperator? left, AttributeBeatsOperator? right) =>
			ReferenceEquals(left, right);

		public static bool operator !=(AttributeBeatsOperator? left, AttributeBeatsOperator? right) =>
			!(left == right);

		public override bool Equals(object? obj) => ReferenceEquals(this, obj);

		public override int GetHashCode() => Value;
	}
#pragma warning restore CA1812

	// ── [LuaMetamethod] attribute ────────────────────────────────────────

	[Fact]
	public void Attribute_ToString_BeatsToStringConvention()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "u", new Tagged("a"));

		var result = state.Execute("return tostring(u)");

		Assert.Equal("Tagged:a", result.FirstValue().Str());
	}

	[Fact]
	public void Attribute_InstanceEq_ComparesInLua()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "a", new Tagged("same"));
		UserDataMetatableGenerator.RegisterObject(state, "b", new Tagged("same"));
		UserDataMetatableGenerator.RegisterObject(state, "c", new Tagged("other"));

		Assert.True(state.Execute("return a == b").FirstValue().Bool());
		Assert.False(state.Execute("return a == c").FirstValue().Bool());
		Assert.True(state.Execute("return a ~= c").FirstValue().Bool());
		Assert.False(state.Execute("return a ~= b").FirstValue().Bool());
	}

	[Fact]
	public void Attribute_Eq_AgainstOtherTypes_IsFalseWithoutError()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "a", new Tagged("a"));
		UserDataMetatableGenerator.RegisterObject(state, "n", new StaticMetamethod(1));

		Assert.False(state.Execute("return a == a.Id").FirstValue().Bool());
		Assert.True(state.Execute("return a ~= a.Id").FirstValue().Bool());
		Assert.False(state.Execute("return a == 5").FirstValue().Bool());
		Assert.False(state.Execute("return a == n").FirstValue().Bool());
	}

	[Fact]
	public void Attribute_StaticMethod_ReceivesBothOperands()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "a", new StaticMetamethod(5));
		UserDataMetatableGenerator.RegisterObject(state, "b", new StaticMetamethod(5));
		UserDataMetatableGenerator.RegisterObject(state, "c", new StaticMetamethod(6));

		Assert.True(state.Execute("return a == b").FirstValue().Bool());
		Assert.False(state.Execute("return a == c").FirstValue().Bool());
	}

	[Fact]
	public void Attribute_Len_BeatsCountConvention()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "c", new AttributedLength());

		Assert.Equal(7.0, state.Execute("return #c").FirstValue().Number());
	}

	[Fact]
	public void Attribute_MarkedMethod_IsHiddenFromIndex()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "u", new Tagged("a"));

		state.Execute("return u.Describe").FirstValue().IsNilValue();
		state.Execute("return u.SameTag").FirstValue().IsNilValue();
	}

	[Fact]
	public void Attribute_BeatsOperator()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "a", new AttributeBeatsOperator(1));
		UserDataMetatableGenerator.RegisterObject(state, "b", new AttributeBeatsOperator(2));

		// The operator would say false, the attribute says true.
		Assert.True(state.Execute("return a == b").FirstValue().Bool());
	}

	// ── Static operators ─────────────────────────────────────────────────

	[Fact]
	public void Operator_Equality_ResolvesToEq()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "a", new OpNumber(4));
		UserDataMetatableGenerator.RegisterObject(state, "b", new OpNumber(4));
		UserDataMetatableGenerator.RegisterObject(state, "c", new OpNumber(5));

		Assert.True(state.Execute("return a == b").FirstValue().Bool());
		Assert.False(state.Execute("return a == c").FirstValue().Bool());
		Assert.True(state.Execute("return a ~= c").FirstValue().Bool());
	}

	[Fact]
	public void Operator_LessThan_ResolvesToLt_AndGreaterThanSwaps()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "a", new OpNumber(4));
		UserDataMetatableGenerator.RegisterObject(state, "b", new OpNumber(5));

		Assert.True(state.Execute("return a < b").FirstValue().Bool());
		Assert.False(state.Execute("return b < a").FirstValue().Bool());
		Assert.True(state.Execute("return b > a").FirstValue().Bool());
		Assert.False(state.Execute("return a > b").FirstValue().Bool());
	}

	[Fact]
	public void Operator_Addition_ResolvesToAdd()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "a", new OpNumber(4));
		UserDataMetatableGenerator.RegisterObject(state, "b", new OpNumber(5));

		Assert.Equal(9.0, state.Execute("return (a + b).Value").FirstValue().Number());
	}

	[Fact]
	public void Operator_UnaryMinus_ResolvesToUnm()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "a", new OpNumber(4));

		Assert.Equal(-4.0, state.Execute("return (-a).Value").FirstValue().Number());
	}

	[Fact]
	public void Operator_Metatable_CarriesTheEvent()
	{
		var mt = UserDataMetatableGenerator.CreateMetatable(typeof(OpNumber));

		Assert.True(mt.ContainsKey(LuaMetatableEvent.Eq));
		Assert.True(mt.ContainsKey(LuaMetatableEvent.Lt));
		Assert.True(mt.ContainsKey(LuaMetatableEvent.Add));
		Assert.True(mt.ContainsKey(LuaMetatableEvent.Unm));
	}

	[Fact]
	public void Operator_WithoutAnyDeclaration_KeepsConventionToString()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "a", new OpNumber(1));

		// No __tostring attribute and no operator for it: the convention still wins.
		Assert.Equal(typeof(OpNumber).FullName, state.Execute("return tostring(a)").FirstValue().Str());
	}
}
