using System.Threading.Tasks;
using AsyncLua.Values;

namespace AsyncLua.Tests.Values;

/// <summary>
/// Covers the four <see cref="LuaValue"/> read entry points: the generic and the
/// <see cref="Type"/>-based <c>TryRead</c>/<c>Read</c> pairs. Every case runs both
/// variants side by side and compares the outcome, so the two implementations
/// cannot drift apart.
/// </summary>
public class LuaValueReadTests
{
	private sealed class DummyTarget
	{
	}

	private static void AssertRead<T>(LuaValue value, T expected)
	{
		Assert.True(value.TryRead<T>(out var genericValue));
		Assert.True(value.TryRead(typeof(T), out var typedValue));
		Assert.Equal(expected, genericValue);
		Assert.Equal((object?)expected, typedValue);
		Assert.Equal(expected, value.Read<T>());
		Assert.Equal((object?)expected, value.Read(typeof(T)));
	}

	private static void AssertReadFails<T>(LuaValue value)
	{
		Assert.False(value.TryRead<T>(out _));
		Assert.False(value.TryRead(typeof(T), out var typedValue));
		Assert.Null(typedValue);
		Assert.Throws<InvalidOperationException>(() => value.Read<T>());
		Assert.Throws<InvalidOperationException>(() => value.Read(typeof(T)));
	}

	// ── Numbers ──────────────────────────────────────────────────────

	[Fact]
	public void TryRead_Number_FloatingPointTypes()
	{
		AssertRead(new LuaValue(3.5), 3.5);
		AssertRead(new LuaValue(3.5), 3.5f);
		AssertRead(new LuaValue(double.NaN), double.NaN);
		AssertRead(new LuaValue(double.PositiveInfinity), double.PositiveInfinity);
		AssertRead(new LuaValue(double.NegativeInfinity), double.NegativeInfinity);
	}

	[Fact]
	public void TryRead_Number_IntegerTypes_ExactValues()
	{
		AssertRead(new LuaValue(42), 42);
		AssertRead(new LuaValue(42), 42L);
		AssertRead(new LuaValue(42), 42U);
		AssertRead(new LuaValue(42), 42UL);
		AssertRead(new LuaValue(42), (short)42);
		AssertRead(new LuaValue(42), (ushort)42);
		AssertRead(new LuaValue(42), (byte)42);
		AssertRead(new LuaValue(42), (sbyte)42);
		AssertRead(new LuaValue(-1), -1);
		AssertRead(new LuaValue(0), 0);
	}

	[Fact]
	public void TryRead_Number_IntegerTypes_RejectFractionalAndOutOfRange()
	{
		AssertReadFails<int>(new LuaValue(3.5));
		AssertReadFails<int>(new LuaValue(-3.5));
		AssertReadFails<long>(new LuaValue(0.5));
		AssertReadFails<byte>(new LuaValue(255.5));

		AssertRead(new LuaValue(255), (byte)255);
		AssertReadFails<byte>(new LuaValue(256));
		AssertReadFails<byte>(new LuaValue(-1));
		AssertReadFails<sbyte>(new LuaValue(128));
		AssertReadFails<sbyte>(new LuaValue(-129));
		AssertReadFails<short>(new LuaValue(32768));
		AssertReadFails<short>(new LuaValue(-32769));
		AssertRead(new LuaValue(65535), (ushort)65535);
		AssertReadFails<ushort>(new LuaValue(65536));
		AssertReadFails<ushort>(new LuaValue(-1));
		AssertRead(new LuaValue(2147483647), int.MaxValue);
		AssertRead(new LuaValue(-2147483648), int.MinValue);
		AssertReadFails<int>(new LuaValue(2147483648));
		AssertReadFails<int>(new LuaValue(-2147483649));
		AssertRead(new LuaValue(4294967295), uint.MaxValue);
		AssertReadFails<uint>(new LuaValue(4294967296));
		AssertReadFails<uint>(new LuaValue(-1));
	}

	[Fact]
	public void TryRead_Number_LongAndUlong_Boundaries()
	{
		AssertRead(new LuaValue(-9223372036854775808.0), long.MinValue);
		AssertRead(new LuaValue(9007199254740992.0), 9007199254740992L);
		AssertReadFails<long>(new LuaValue(9223372036854775808.0));

		AssertRead(new LuaValue(9007199254740992.0), 9007199254740992UL);
		AssertReadFails<ulong>(new LuaValue(18446744073709551616.0));
		AssertReadFails<ulong>(new LuaValue(-1));
	}

	[Fact]
	public void TryRead_Number_Decimal()
	{
		AssertRead(new LuaValue(12.5), 12.5m);
		AssertRead(new LuaValue(42), 42m);
		AssertReadFails<decimal>(new LuaValue(double.NaN));
		AssertReadFails<decimal>(new LuaValue(double.PositiveInfinity));
		AssertReadFails<decimal>(new LuaValue(1e40));
	}

	// ── Boolean and string ───────────────────────────────────────────

	[Fact]
	public void TryRead_Boolean()
	{
		AssertRead(new LuaValue(true), true);
		AssertRead(new LuaValue(false), false);
		AssertReadFails<int>(new LuaValue(true));
		AssertReadFails<double>(new LuaValue(true));
		AssertReadFails<string>(new LuaValue(true));
	}

	[Fact]
	public void TryRead_String()
	{
		AssertRead(new LuaValue("hello"), "hello");
		AssertRead(new LuaValue(""), "");
		AssertReadFails<string>(new LuaValue(42));
		AssertReadFails<string>(new LuaValue(true));
		AssertReadFails<int>(new LuaValue("hello"));
	}

	[Fact]
	public void TryRead_NumericString_ParsesIntoNumericTypes()
	{
		AssertRead(new LuaValue("42"), 42);
		AssertRead(new LuaValue("42"), 42.0);
		AssertRead(new LuaValue(" 42 "), 42);
		AssertRead(new LuaValue("0x10"), 16);
		AssertRead(new LuaValue("3.5"), 3.5);
		AssertReadFails<int>(new LuaValue("3.5"));
		AssertReadFails<int>(new LuaValue("not a number"));
		AssertReadFails<double>(new LuaValue(""));
	}

	// ── Nil and nullable ─────────────────────────────────────────────

	[Fact]
	public void TryRead_Nil()
	{
		AssertRead(LuaValue.Nil, LuaValue.Nil);
		AssertReadFails<string>(LuaValue.Nil);
		AssertReadFails<int>(LuaValue.Nil);
		AssertReadFails<double>(LuaValue.Nil);
		AssertReadFails<bool>(LuaValue.Nil);
		AssertReadFails<object>(LuaValue.Nil);
		AssertReadFails<LuaTable>(LuaValue.Nil);
		AssertReadFails<LuaFunction>(LuaValue.Nil);
		AssertReadFails<LuaUserData>(LuaValue.Nil);
		AssertReadFails<Task<LuaValue[]>>(LuaValue.Nil);
	}

	[Fact]
	public void TryRead_Nullable()
	{
		AssertRead<int?>(LuaValue.Nil, null);
		AssertRead<double?>(LuaValue.Nil, null);
		AssertRead<int?>(new LuaValue(42), 42);
		AssertRead<double?>(new LuaValue(3.5), 3.5);
		AssertRead<int?>(new LuaValue("42"), 42);
		AssertReadFails<int?>(new LuaValue(3.5));
		AssertReadFails<int?>(new LuaValue("nope"));
	}

	// ── Reference payloads ───────────────────────────────────────────

	[Fact]
	public void TryRead_LuaValue_Self()
	{
		var table = new LuaValue(new LuaTable());
		var number = new LuaValue(42);
		var boolean = new LuaValue(true);

		AssertRead(table, table);
		AssertRead(number, number);
		AssertRead(boolean, boolean);
	}

	[Fact]
	public void TryRead_Table()
	{
		var table = new LuaTable();
		table.Set("x", 1);
		var value = new LuaValue(table);

		AssertRead(value, table);
		AssertRead<LuaObject>(value, table);
		AssertRead<object>(value, table);
		AssertReadFails<LuaFunction>(value);
		AssertReadFails<LuaUserData>(value);
		AssertReadFails<string>(value);
	}

	[Fact]
	public void TryRead_Function()
	{
		var callback = new LuaCallbackFunction((ctx, args) => args, "echo");
		var value = new LuaValue(callback);

		AssertRead(value, callback);
		AssertRead<LuaFunction>(value, callback);
		AssertRead<LuaObject>(value, callback);
		AssertRead<object>(value, callback);
		AssertReadFails<LuaCallbackFunction>(new LuaValue(new LuaTable()));
		AssertReadFails<LuaTable>(value);
	}

	[Fact]
	public void TryRead_UserData_WrapperAndTarget()
	{
		var target = new DummyTarget();
		var userData = new LuaUserData(target);
		var value = new LuaValue(userData);

		AssertRead(value, userData);
		AssertRead<LuaUserData>(value, userData);
		AssertRead<LuaObject>(value, userData);
		AssertRead<object>(value, userData);
		AssertRead(value, target);
		AssertReadFails<LuaTable>(value);
		AssertReadFails<string>(value);
		AssertReadFails<DummyTarget>(new LuaValue(new LuaUserData(new object())));
	}

	[Fact]
	public void TryRead_Thread()
	{
		var callback = new LuaCallbackFunction((ctx, args) => [], "co");
		var thread = new LuaThread(callback);
		var value = new LuaValue(thread);

		AssertRead(value, thread);
		AssertRead<LuaObject>(value, thread);
		AssertRead<object>(value, thread);
		AssertReadFails<LuaThread>(new LuaValue(new LuaTable()));
		AssertReadFails<LuaTable>(value);
	}

	[Fact]
	public void TryRead_Task()
	{
		var task = Task.FromResult<LuaValue[]>([new LuaValue(1)]);
		var value = new LuaValue(task);

		AssertRead(value, task);
		AssertRead<Task<LuaValue[]>>(value, task);
		AssertRead<object>(value, task);
		AssertReadFails<Task<LuaValue[]>>(new LuaValue(1));
	}

	[Fact]
	public void TryRead_TaskSource()
	{
		var source = new TaskCompletionSource<LuaValue[]>();
		var value = LuaValue.FromTaskSource(source);

		AssertRead(value, source);
		AssertRead<TaskCompletionSource<LuaValue[]>>(value, source);
		AssertRead<Task<LuaValue[]>>(value, source.Task);
		AssertRead<object>(value, source.Task);
		AssertReadFails<TaskCompletionSource<LuaValue[]>>(new LuaValue(1));
	}

	// ── Read failure contract ────────────────────────────────────────

	[Fact]
	public void Read_NullTargetType_Throws()
	{
		var value = new LuaValue(42);

		Assert.Throws<ArgumentNullException>(() => value.TryRead(null!, out _));
		Assert.Throws<ArgumentNullException>(() => value.Read(null!));
	}

	[Fact]
	public void Read_Mismatch_ReportsSourceAndTargetTypes()
	{
		var ex = Assert.Throws<InvalidOperationException>(() => new LuaValue(42).Read<string>());
		Assert.Contains("number", ex.Message);
		Assert.Contains("System.String", ex.Message);

		var typedEx = Assert.Throws<InvalidOperationException>(() => new LuaValue(42).Read(typeof(string)));
		Assert.Equal(ex.Message, typedEx.Message);
	}
}
