using AsyncLua.Interpreting;
using AsyncLua.Values;

namespace AsyncLua.Tests.Interpreting;

public class ExtendedOperatorInterpreterTests
{
	private static FunctionPrototype MakeProto(Instruction[] instructions, int maxRegSize = 1, LuaValue[]? constants = null)
	{
		return new FunctionPrototype(
			instructions,
			maxRegSize,
			false,
			constants ?? Array.Empty<LuaValue>(),
			Array.Empty<FunctionPrototype>());
	}

	private static LuaCallingContext Context() => new LuaState().CreateContext();

	// ── POW ───────────────────────────────────────────────────────────

	[Fact]
	public void Pow_TwoNumbers_ReturnsPower()
	{
		// R[0] = K[0] ^ K[1]  (2 ^ 3 = 8)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.POW, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(2), new LuaValue(3) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(8.0, result.FirstValue().Number());
	}

	[Fact]
	public void Pow_ZeroExponent_ReturnsOne()
	{
		// R[0] = K[0] ^ K[1]  (5 ^ 0 = 1)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.POW, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(5), new LuaValue(0) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(1.0, result.FirstValue().Number());
	}

	// ── MOD ───────────────────────────────────────────────────────────

	[Fact]
	public void Mod_PositivePositive_ReturnsFloorModulo()
	{
		// R[0] = K[0] % K[1]  (10 % 3 = 1)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.MOD, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(10), new LuaValue(3) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(1.0, result.FirstValue().Number());
	}

	[Fact]
	public void Mod_NegativePositive_ReturnsFloorModulo()
	{
		// R[0] = K[0] % K[1]  (-10 % 3 = 2)  — Lua floor-modulo
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.MOD, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(-10), new LuaValue(3) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(2.0, result.FirstValue().Number());
	}

	[Fact]
	public void Mod_PositiveNegative_ReturnsFloorModulo()
	{
		// R[0] = K[0] % K[1]  (10 % -3 = -2)  — Lua floor-modulo
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.MOD, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(10), new LuaValue(-3) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(-2.0, result.FirstValue().Number());
	}

	[Fact]
	public void Mod_ByZero_Throws()
	{
		// R[0] = K[0] % K[1]  (10 % 0 → error)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.MOD, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(10), new LuaValue(0) });

		Assert.Throws<LuaRuntimeException>(() => AsyncLuaInterpreter.Call(proto, Context()));
	}

	// ── CONCAT ────────────────────────────────────────────────────────

	[Fact]
	public void Concat_TwoStrings_ReturnsConcatenated()
	{
		// R[0] = K[0] .. K[1]  ("hello" .. " world" = "hello world")
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.CONCAT, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue("hello"), new LuaValue(" world") });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		var str = result.FirstValue().Str();
		Assert.Equal("hello world", str);
	}

	[Fact]
	public void Concat_NumberAndString_ReturnsConcatenated()
	{
		// R[0] = K[0] .. K[1]  (42 .. " is the answer")
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.CONCAT, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(42), new LuaValue(" is the answer") });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		var str = result.FirstValue().Str();
		Assert.Equal("42 is the answer", str);
	}

	[Fact]
	public void Concat_NonStringOrNumber_Throws()
	{
		// R[0] = true .. "text"  → error
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.CONCAT, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { LuaValue.True, new LuaValue("text") });

		Assert.Throws<LuaRuntimeException>(() => AsyncLuaInterpreter.Call(proto, Context()));
	}

	// ── UNM ───────────────────────────────────────────────────────────

	[Fact]
	public void Unm_PositiveNumber_ReturnsNegative()
	{
		// R[0] = -K[0]  (-42 = -42)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.UNM, a: 0, b: 0, c: 0, flags: OpFlags.KB),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(42) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(-42.0, result.FirstValue().Number());
	}

	[Fact]
	public void Unm_NegativeNumber_ReturnsPositive()
	{
		// R[0] = -K[0]  (-(-42) = 42)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.UNM, a: 0, b: 0, c: 0, flags: OpFlags.KB),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(-42) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public void Unm_NonNumber_Throws()
	{
		// R[0] = -"hello"  → error
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.UNM, a: 0, b: 0, c: 0, flags: OpFlags.KB),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue("hello") });

		Assert.Throws<LuaRuntimeException>(() => AsyncLuaInterpreter.Call(proto, Context()));
	}

	// ── NOT ───────────────────────────────────────────────────────────

	[Fact]
	public void Not_True_ReturnsFalse()
	{
		// R[0] = not K[0]  (not true → false)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.NOT, a: 0, b: 0, c: 0, flags: OpFlags.KB),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { LuaValue.True });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(LuaValue.False, result.FirstValue());
	}

	[Fact]
	public void Not_False_ReturnsTrue()
	{
		// R[0] = not K[0]  (not false → true)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.NOT, a: 0, b: 0, c: 0, flags: OpFlags.KB),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { LuaValue.False });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(LuaValue.True, result.FirstValue());
	}

	[Fact]
	public void Not_Nil_ReturnsTrue()
	{
		// R[0] = not K[0]  (not nil → true)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.NOT, a: 0, b: 0, c: 0, flags: OpFlags.KB),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { LuaValue.Nil });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(LuaValue.True, result.FirstValue());
	}

	[Fact]
	public void Not_Number_ReturnsFalse()
	{
		// R[0] = not K[0]  (not 0 → false, because 0 is truthy in Lua)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.NOT, a: 0, b: 0, c: 0, flags: OpFlags.KB),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(0) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(LuaValue.False, result.FirstValue());
	}

	// ── LEN ───────────────────────────────────────────────────────────

	[Fact]
	public void Len_String_ReturnsLength()
	{
		// R[0] = #K[0]  (#"hello" = 5)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.LEN, a: 0, b: 0, c: 0, flags: OpFlags.KB),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue("hello") });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(5.0, result.FirstValue().Number());
	}

	[Fact]
	public void Len_EmptyString_ReturnsZero()
	{
		// R[0] = #K[0]  (#"" = 0)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.LEN, a: 0, b: 0, c: 0, flags: OpFlags.KB),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { LuaValue.EmptyString });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(0.0, result.FirstValue().Number());
	}

	[Fact]
	public void Len_Table_ReturnsArrayLength()
	{
		// Build table with 3 array values, then get #table
		// R[0] = {}; R[0][1]="a"; R[0][2]="b"; R[0][3]="c"; R[1] = #R[0]; return R[1]
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.NEWTABLE, a: 0, b: 0, c: 0, flags: OpFlags.None),
			new Instruction(OpCode.SETTABLE, a: 0, b: 1, c: 0, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.SETTABLE, a: 0, b: 2, c: 4, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.SETTABLE, a: 0, b: 3, c: 5, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.LEN, a: 1, b: 0, c: 0, flags: OpFlags.None),
			new Instruction(OpCode.RETURN, a: 1, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 2, constants: new LuaValue[]
		{
			new LuaValue("a"),   // K[0]
            new LuaValue(1),     // K[1]
            new LuaValue(2),     // K[2]
            new LuaValue(3),     // K[3]
            new LuaValue("b"),   // K[4]
            new LuaValue("c"),   // K[5]
        });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(3.0, result.FirstValue().Number());
	}

	[Fact]
	public void Len_Nil_Throws()
	{
		// R[0] = #K[0]  (#nil → error)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.LEN, a: 0, b: 0, c: 0, flags: OpFlags.KB),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { LuaValue.Nil });

		Assert.Throws<LuaRuntimeException>(() => AsyncLuaInterpreter.Call(proto, Context()));
	}

	// ── NE ────────────────────────────────────────────────────────────

	[Fact]
	public void Ne_TwoEqualNumbers_ReturnsFalse()
	{
		// R[0] = (K[0] ~= K[1])  — 42 ~= 42 → false
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.NE, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(42), new LuaValue(42) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(LuaValue.False, result.FirstValue());
	}

	[Fact]
	public void Ne_TwoDifferentNumbers_ReturnsTrue()
	{
		// R[0] = (K[0] ~= K[1])  — 42 ~= 99 → true
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.NE, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(42), new LuaValue(99) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(LuaValue.True, result.FirstValue());
	}

	[Fact]
	public void Ne_TwoEqualStrings_ReturnsFalse()
	{
		// R[0] = (K[0] ~= K[1])  — "abc" ~= "abc" → false
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.NE, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue("abc"), new LuaValue("abc") });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(LuaValue.False, result.FirstValue());
	}

	[Fact]
	public void Ne_TwoDifferentStrings_ReturnsTrue()
	{
		// R[0] = (K[0] ~= K[1])  — "abc" ~= "xyz" → true
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.NE, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue("abc"), new LuaValue("xyz") });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(LuaValue.True, result.FirstValue());
	}

	// ── BAND ──────────────────────────────────────────────────────────

	[Fact]
	public void Band_TwoIntegers_ReturnsBitwiseAnd()
	{
		// R[0] = K[0] & K[1]  (0xFF & 0x0F = 0x0F = 15)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.BAND, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(255), new LuaValue(15) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(15.0, result.FirstValue().Number());
	}

	[Fact]
	public void Band_SimpleValues_ReturnsCorrect()
	{
		// R[0] = K[0] & K[1]  (5 & 3 = 1)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.BAND, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(5), new LuaValue(3) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(1.0, result.FirstValue().Number());
	}

	[Fact]
	public void Band_NonInteger_Throws()
	{
		// R[0] = 3.5 & 2  → error
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.BAND, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(3.5), new LuaValue(2) });

		Assert.Throws<LuaRuntimeException>(() => AsyncLuaInterpreter.Call(proto, Context()));
	}

	// ── BOR ───────────────────────────────────────────────────────────

	[Fact]
	public void Bor_TwoIntegers_ReturnsBitwiseOr()
	{
		// R[0] = K[0] | K[1]  (0x0F | 0xF0 = 0xFF = 255)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.BOR, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(15), new LuaValue(240) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(255.0, result.FirstValue().Number());
	}

	[Fact]
	public void Bor_SimpleValues_ReturnsCorrect()
	{
		// R[0] = K[0] | K[1]  (5 | 2 = 7)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.BOR, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(5), new LuaValue(2) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(7.0, result.FirstValue().Number());
	}

	// ── BXOR ──────────────────────────────────────────────────────────

	[Fact]
	public void Bxor_TwoIntegers_ReturnsBitwiseXor()
	{
		// R[0] = K[0] ~ K[1]  (0xFF ^ 0x0F = 0xF0 = 240)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.BXOR, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(255), new LuaValue(15) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(240.0, result.FirstValue().Number());
	}

	[Fact]
	public void Bxor_SimpleValues_ReturnsCorrect()
	{
		// R[0] = K[0] ~ K[1]  (5 ^ 3 = 6)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.BXOR, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(5), new LuaValue(3) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(6.0, result.FirstValue().Number());
	}

	// ── SHL ───────────────────────────────────────────────────────────

	[Fact]
	public void Shl_PositiveShift_ReturnsShifted()
	{
		// R[0] = K[0] << K[1]  (1 << 3 = 8)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.SHL, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(1), new LuaValue(3) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(8.0, result.FirstValue().Number());
	}

	[Fact]
	public void Shl_LargerShift_ReturnsCorrect()
	{
		// R[0] = K[0] << K[1]  (5 << 2 = 20)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.SHL, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(5), new LuaValue(2) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(20.0, result.FirstValue().Number());
	}

	// ── SHR ───────────────────────────────────────────────────────────

	[Fact]
	public void Shr_PositiveShift_ReturnsShifted()
	{
		// R[0] = K[0] >> K[1]  (8 >> 3 = 1)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.SHR, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(8), new LuaValue(3) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(1.0, result.FirstValue().Number());
	}

	[Fact]
	public void Shr_LargerShift_ReturnsCorrect()
	{
		// R[0] = K[0] >> K[1]  (20 >> 2 = 5)
		var proto = MakeProto(new[]
		{
			new Instruction(OpCode.SHR, a: 0, b: 0, c: 1, flags: OpFlags.KB | OpFlags.KC),
			new Instruction(OpCode.RETURN, a: 0, b: 1, c: 0, flags: OpFlags.None),
		}, maxRegSize: 1, constants: new LuaValue[] { new LuaValue(20), new LuaValue(2) });

		var result = AsyncLuaInterpreter.Call(proto, Context());
		Assert.Equal(5.0, result.FirstValue().Number());
	}
}
