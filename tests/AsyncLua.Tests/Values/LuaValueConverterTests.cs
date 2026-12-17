using AsyncLua.Values;

namespace AsyncLua.Tests.Values;

/// <summary>
/// Tests for <see cref="LuaValueConverter"/>: CLR ↔ LuaValue conversion.
/// </summary>
public class LuaValueConverterTests
{
	// ── ToLuaValue: null ───────────────────────────────────────────────

	[Fact]
	public void ToLuaValue_Null_ReturnsNil()
	{
		var result = LuaValueConverter.ToLuaValue(null);
		result.IsNilValue();
	}

	// ── ToLuaValue: primitives ──────────────────────────────────────────

	[Fact]
	public void ToLuaValue_BoolTrue_ReturnsBoolean()
	{
		var result = LuaValueConverter.ToLuaValue(true);
		var b = result.Bool();
		Assert.True(b);
	}

	[Fact]
	public void ToLuaValue_BoolFalse_ReturnsBoolean()
	{
		var result = LuaValueConverter.ToLuaValue(false);
		var b = result.Bool();
		Assert.False(b);
	}

	[Fact]
	public void ToLuaValue_Int_ReturnsNumber()
	{
		var result = LuaValueConverter.ToLuaValue(42);
		var n = result.Number();
		Assert.Equal(42.0, n);
	}

	[Fact]
	public void ToLuaValue_Double_ReturnsNumber()
	{
		var result = LuaValueConverter.ToLuaValue(3.14);
		var n = result.Number();
		Assert.Equal(3.14, n);
	}

	[Fact]
	public void ToLuaValue_String_ReturnsString()
	{
		var result = LuaValueConverter.ToLuaValue("hello");
		var s = result.Str();
		Assert.Equal("hello", s);
	}

	[Fact]
	public void ToLuaValue_Char_ReturnsString()
	{
		var result = LuaValueConverter.ToLuaValue('A');
		var s = result.Str();
		Assert.Equal("A", s);
	}

	[Fact]
	public void ToLuaValue_Decimal_ReturnsNumber()
	{
		var result = LuaValueConverter.ToLuaValue(123.456m);
		var n = result.Number();
		Assert.Equal(123.456, n);
	}

	[Fact]
	public void ToLuaValue_Enum_ReturnsString()
	{
		var result = LuaValueConverter.ToLuaValue(StringComparison.Ordinal);
		var s = result.Str();
		Assert.Equal("Ordinal", s);
	}

	// ── ToLuaValue: LuaValue pass-through ───────────────────────────────

	[Fact]
	public void ToLuaValue_LuaValue_ReturnsSame()
	{
		var original = new LuaValue(99.0);
		var result = LuaValueConverter.ToLuaValue(original);
		Assert.Equal(original, result);
	}

	// ── ToLuaValue: arrays ──────────────────────────────────────────────

	[Fact]
	public void ToLuaValue_IntArray_ReturnsTable()
	{
		var result = LuaValueConverter.ToLuaValue(new[] { 10, 20, 30 });
		var table = result.Table();
		Assert.Equal(3, table.Length);
		Assert.Equal(10.0, table.Get(1).Number());
		Assert.Equal(20.0, table.Get(2).Number());
		Assert.Equal(30.0, table.Get(3).Number());
	}

	[Fact]
	public void ToLuaValue_StringArray_ReturnsTable()
	{
		var result = LuaValueConverter.ToLuaValue(new[] { "a", "b" });
		var table = result.Table();
		Assert.Equal(2, table.Length);
		Assert.Equal("a", table.Get(1).Str());
		Assert.Equal("b", table.Get(2).Str());
	}

	// ── ToLuaValue: IEnumerable (List) ──────────────────────────────────

	[Fact]
	public void ToLuaValue_List_ReturnsTable()
	{
		var result = LuaValueConverter.ToLuaValue(new List<int> { 1, 2, 3 });
		var table = result.Table();
		Assert.Equal(3, table.Length);
		Assert.Equal(1.0, table.Get(1).Number());
		Assert.Equal(2.0, table.Get(2).Number());
		Assert.Equal(3.0, table.Get(3).Number());
	}

	// ── ToLuaValue: Dictionary ──────────────────────────────────────────

	[Fact]
	public void ToLuaValue_Dictionary_ReturnsTable()
	{
		var dict = new Dictionary<string, int> { ["one"] = 1, ["two"] = 2 };
		var result = LuaValueConverter.ToLuaValue(dict);
		var table = result.Table();
		Assert.Equal(1.0, table.Get("one").Number());
		Assert.Equal(2.0, table.Get("two").Number());
	}

	// ── ToLuaValue: UserData fallback ───────────────────────────────────

	[Fact]
	public void ToLuaValue_UnknownObject_ReturnsUserData()
	{
		var obj = new object();
		var result = LuaValueConverter.ToLuaValue(obj);
		var ud = result.UserData();
		Assert.Same(obj, ud.Target);
		Assert.Equal("Object", ud.UserDataTypeName);
	}

	// ── ToClrObject: generic ────────────────────────────────────────────

	[Fact]
	public void ToClrObject_Generic_Int()
	{
		var result = LuaValueConverter.ToClrObject<int>(new LuaValue(42.0));
		Assert.Equal(42, result);
	}

	[Fact]
	public void ToClrObject_Generic_String()
	{
		var result = LuaValueConverter.ToClrObject<string>(new LuaValue("test"));
		Assert.Equal("test", result);
	}

	[Fact]
	public void ToClrObject_Generic_Bool()
	{
		var result = LuaValueConverter.ToClrObject<bool>(LuaValue.FromBoolean(true));
		Assert.True(result);
	}

	[Fact]
	public void ToClrObject_Generic_NullableInt_FromNil()
	{
		var result = LuaValueConverter.ToClrObject<int?>(LuaValue.Nil);
		Assert.Null(result);
	}

	[Fact]
	public void ToClrObject_Generic_Int_FromNil_ReturnsDefault()
	{
		var result = LuaValueConverter.ToClrObject<int>(LuaValue.Nil);
		Assert.Equal(0, result);
	}

	// ── ToClrObject: typed ──────────────────────────────────────────────

	[Fact]
	public void ToClrObject_String_FromNumber()
	{
		var result = LuaValueConverter.ToClrObject(new LuaValue(123.0), typeof(string));
		Assert.Equal("123", result);
	}

	[Fact]
	public void ToClrObject_Int_FromString()
	{
		var result = LuaValueConverter.ToClrObject(new LuaValue("456"), typeof(int));
		Assert.Equal(456, result);
	}

	[Fact]
	public void ToClrObject_Double_FromInt()
	{
		var result = LuaValueConverter.ToClrObject(new LuaValue(42), typeof(double));
		Assert.Equal(42.0, result);
	}

	[Fact]
	public void ToClrObject_UserData_ReturnsTarget()
	{
		var obj = new object();
		var ud = new LuaUserData(obj);
		var result = LuaValueConverter.ToClrObject(ud, typeof(object));
		Assert.Same(obj, result);
	}

	// ── Roundtrip ───────────────────────────────────────────────────────

	[Fact]
	public void Roundtrip_Int()
	{
		var original = 12345;
		var lua = LuaValueConverter.ToLuaValue(original);
		var back = LuaValueConverter.ToClrObject<int>(lua);
		Assert.Equal(original, back);
	}

	[Fact]
	public void Roundtrip_String()
	{
		var original = "Hello, Lua!";
		var lua = LuaValueConverter.ToLuaValue(original);
		var back = LuaValueConverter.ToClrObject<string>(lua);
		Assert.Equal(original, back);
	}

	[Fact]
	public void Roundtrip_Double()
	{
		var original = 3.1415926535;
		var lua = LuaValueConverter.ToLuaValue(original);
		var back = LuaValueConverter.ToClrObject<double>(lua);
		Assert.Equal(original, back);
	}

	[Fact]
	public void Roundtrip_IntArray()
	{
		var original = new[] { 1, 2, 3, 4, 5 };
		var lua = LuaValueConverter.ToLuaValue(original);
		var back = LuaValueConverter.ToClrObject<int[]>(lua);
		Assert.NotNull(back);
		Assert.Equal(original, back);
	}

	[Fact]
	public void Roundtrip_StringArray()
	{
		var original = new[] { "x", "y", "z" };
		var lua = LuaValueConverter.ToLuaValue(original);
		var back = LuaValueConverter.ToClrObject<string[]>(lua);
		Assert.NotNull(back);
		Assert.Equal(original, back);
	}
}
