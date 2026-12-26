using System.Globalization;
using AsyncLua.Values;

namespace AsyncLua.Tests.Values;

/// <summary>
/// Tests for the parameter and result conversions of <see cref="UserDataMetatableGenerator"/>: enums, delegates,
/// tables mapped to collections, dictionaries and objects, ref/out parameters, ValueTask and tuples.
/// </summary>
public class UserDataMetatableGeneratorConversionTests
{
	private static LuaState CreateState()
	{
		var state = new LuaState();
		state.LoadDefaultLibraries();
		return state;
	}

	// ── Helper types ─────────────────────────────────────────────────────

#pragma warning disable CA1812
	private enum PaintColor
	{
		None,
		Red,
		Green
	}

	private sealed class Palette
	{
		public string Mix(PaintColor first, PaintColor second) => $"{first}+{second}";

		public PaintColor Favorite() => PaintColor.Green;

		public char Echo(char value) => value;

		public double ParseText(string text) => double.Parse(text, CultureInfo.InvariantCulture);

		public string PassText(string text) => text;
	}

	private sealed class Callbacks
	{
		public int Apply(Func<int, int> callback) => callback(21);

		public void Notify(Action<int> callback) => callback(7);

		public async Task<int> ApplyAsync(Func<int, Task<int>> callback) => await callback(21);
	}

	private sealed class Events
	{
		public event Action<int>? Raised;

		public void Raise(int value) => Raised?.Invoke(value);
	}

	private sealed class DelegateFactory
	{
		public int Seen { get; private set; }

		public Func<int, int> DoublerProperty => value => value * 3;

		public Func<int, int> GetDoubler() => value => value * 2;

		public Action<int> GetSink() => value => Seen = value;

		public Func<int, Task<int>> GetAsyncDoubler() => value => Task.FromResult(value * 2);

		public Func<Func<int, int>, int, int> GetApplier() => (callback, value) => callback(value);
	}

	private sealed class Bag
	{
		public int Total(List<int> values)
		{
			int sum = 0;
			foreach (var value in values)
				sum += value;
			return sum;
		}

		public string Joined(IEnumerable<string> values) => string.Join(",", values);

		public int Unique(HashSet<string> values) => values.Count;

		public int QueueCount(Queue<int> values) => values.Count;

		public int[] Echo(int[] values) => values;

		public int Lookup(Dictionary<string, int> values) => values["a"] + values["b"];

		public string LookupReadOnly(IReadOnlyDictionary<string, int> values) => values["a"].ToString();

		public string ShowOptions(Options options) => $"{options.Surface}:{options.Count}:{options.Nested?.Surface}";

		public string ShowPositional(PositionalOptions options) => $"{options.Title}:{options.Count}";
	}

	private sealed class Options
	{
		public string? Surface { get; set; }
		public int Count { get; set; } = 5;
		public Options? Nested { get; set; }
	}

	private sealed record PositionalOptions(string Title, int Count = 3);

	private sealed class RefOut
	{
		public bool TryParse(string text, out int value) => int.TryParse(text, out value);

		public int Bump(ref int value)
		{
			value += 1;
			return value * 10;
		}
	}

	private sealed class Awaitable
	{
		public async ValueTask<int> ComputeAsync()
		{
			await Task.Yield();
			return 42;
		}

		public ValueTask<int> Pending => new(7);

		public (int Id, string Name) Pair() => (5, "five");

		public Tuple<int, string> ClassPair() => Tuple.Create(6, "six");

		public (int A, (int B, int C)) Nested() => (1, (2, 3));

		public async Task<(int Id, string Name)> PairAsync()
		{
			await Task.Yield();
			return (8, "eight");
		}
	}

	private sealed class Overloads
	{
		public string Pick(object value) => "object";

		public string Pick(int value) => "int";

		public string Any(object value) => "object";

		public string Any(bool value) => "bool";

		public string Maybe(int? value) => value.HasValue ? $"value:{value}" : "nil";

		public string Maybe(string value) => $"text:{value}";

		public string Single(int? value) => value.HasValue ? $"value:{value}" : "nil";
	}
#pragma warning restore CA1812

	// ── Enums and characters ─────────────────────────────────────────────

	[Fact]
	public void Enum_AcceptsStringAndNumber()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "p", new Palette());

		Assert.Equal("Red+Green", state.Execute("return p:Mix('red', 'GREEN')").FirstValue().Str());
		Assert.Equal("Red+Green", state.Execute("return p:Mix(1, 2)").FirstValue().Str());
	}

	[Fact]
	public void Enum_ReturnsName()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "p", new Palette());

		Assert.Equal("Green", state.Execute("return p:Favorite()").FirstValue().Str());
	}

	[Fact]
	public void Char_AcceptsNumberAndString()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "p", new Palette());

		Assert.Equal("A", state.Execute("return p:Echo(65)").FirstValue().Str());
		Assert.Equal("B", state.Execute("return p:Echo('B')").FirstValue().Str());
	}

	[Fact]
	public void Char_OutOfRangeNumber_Throws()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "p", new Palette());

		var exception = Assert.Throws<LuaRuntimeException>(() => state.Execute("return p:Echo(99999)"));
		Assert.Contains("character", exception.Message);
	}

	[Fact]
	public void Culture_ConversionsUseInvariantCulture()
	{
		var previous = CultureInfo.CurrentCulture;
		try
		{
			CultureInfo.CurrentCulture = new CultureInfo("ru-RU");
			var state = CreateState();
			UserDataMetatableGenerator.RegisterObject(state, "p", new Palette());

			Assert.Equal(1.5, state.Execute("return p:ParseText('1.5')").FirstValue().Number());
			Assert.Equal("1.5", state.Execute("return p:PassText(1.5)").FirstValue().Str());
		}
		finally
		{
			CultureInfo.CurrentCulture = previous;
		}
	}

	// ── Delegates ────────────────────────────────────────────────────────

	[Fact]
	public void Delegate_FunctionParameter_ReturnsValue()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "c", new Callbacks());

		Assert.Equal(42.0, state.Execute("return c:Apply(function(x) return x * 2 end)").FirstValue().Number());
	}

	[Fact]
	public void Delegate_ActionParameter_IsCalled()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "c", new Callbacks());

		var result = state.Execute(@"
			seen = 0
			c:Notify(function(x) seen = x end)
			return seen
		");
		Assert.Equal(7.0, result.FirstValue().Number());
	}

	[Fact]
	public async Task Delegate_TaskReturning_IsAwaited()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "c", new Callbacks());

		var result = await state.ExecuteAsync(@"
			local function doubled(x) return x * 2 end
			return await c:ApplyAsync(doubled)
		");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public void Event_LuaHandler_IsInvoked()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "e", new Events());

		var result = state.Execute(@"
			captured = 0
			e:Raised(function(value) captured = value end)
			e:Raise(123)
			return captured
		");
		Assert.Equal(123.0, result.FirstValue().Number());
	}

	// ── Returned delegates ───────────────────────────────

	[Fact]
	public void Delegate_ReturnedToLua_IsCallable()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "d", new DelegateFactory());

		Assert.Equal("function", state.Execute("local f = d:GetDoubler() return type(f)").FirstValue().Str());
		Assert.Equal(42.0, state.Execute("local f = d:GetDoubler() return f(21)").FirstValue().Number());
		Assert.Equal(60.0, state.Execute("return d.DoublerProperty(20)").FirstValue().Number());
	}

	[Fact]
	public void Delegate_ReturnedAction_IsCallable()
	{
		var state = CreateState();
		var factory = new DelegateFactory();
		UserDataMetatableGenerator.RegisterObject(state, "d", factory);

		state.Execute("local a = d:GetSink() a(7)");
		Assert.Equal(7, factory.Seen);
	}

	[Fact]
	public async Task Delegate_ReturnedAsync_IsAwaitable()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "d", new DelegateFactory());

		var result = await state.ExecuteAsync("local f = d:GetAsyncDoubler() return await f(21)");
		Assert.Equal(42.0, result.FirstValue().Number());
	}

	[Fact]
	public void Delegate_ReturnedTakingLuaFunction_InvokesIt()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "d", new DelegateFactory());

		var result = state.Execute("local applier = d:GetApplier() return applier(function(x) return x + 1 end, 10)");
		Assert.Equal(11.0, result.FirstValue().Number());
	}

	// ── Tables: collections and dictionaries ─────────────────────────────

	[Fact]
	public void Table_ConvertsToCollections()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "b", new Bag());

		Assert.Equal(6.0, state.Execute("return b:Total({1, 2, 3})").FirstValue().Number());
		Assert.Equal("a,b", state.Execute("return b:Joined({'a', 'b'})").FirstValue().Str());
		Assert.Equal(2.0, state.Execute("return b:Unique({'a', 'b', 'a'})").FirstValue().Number());
		Assert.Equal(2.0, state.Execute("return b:QueueCount({1, 2})").FirstValue().Number());

		var echoed = state.Execute("local t = b:Echo({1, 2, 3}) return #t, t[2]");
		Assert.Equal(3.0, echoed[0].Number());
		Assert.Equal(2.0, echoed[1].Number());
	}

	[Fact]
	public void Table_ConvertsToDictionaries()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "b", new Bag());

		Assert.Equal(3.0, state.Execute("return b:Lookup({ a = 1, b = 2 })").FirstValue().Number());
		Assert.Equal("1", state.Execute("return b:LookupReadOnly({ a = 1 })").FirstValue().Str());
	}

	// ── Tables: objects ──────────────────────────────────────────────────

	[Fact]
	public void Table_ConvertsToObject_WithNestedObjectAndDefaults()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "b", new Bag());

		Assert.Equal("rail:3:inner", state.Execute(@"
			return b:ShowOptions({ surface = 'rail', count = 3, nested = { surface = 'inner' } })
		").FirstValue().Str());
		Assert.Equal("rail:5:", state.Execute("return b:ShowOptions({ surface = 'rail' })").FirstValue().Str());
	}

	[Fact]
	public void Table_ConvertsToPositionalRecord()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "b", new Bag());

		Assert.Equal("hello:3", state.Execute("return b:ShowPositional({ title = 'hello' })").FirstValue().Str());
		Assert.Equal("hello:9", state.Execute("return b:ShowPositional({ title = 'hello', count = 9 })").FirstValue().Str());
	}

	[Fact]
	public void Table_UnknownMember_Throws()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "b", new Bag());

		var exception = Assert.Throws<LuaRuntimeException>(() => state.Execute("return b:ShowOptions({ bogus = 1 })"));
		Assert.Contains("unknown member", exception.Message);
	}

	[Fact]
	public void Table_NonStringKey_Throws()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "b", new Bag());

		var exception = Assert.Throws<LuaRuntimeException>(() => state.Execute("return b:ShowOptions({ 'x' })"));
		Assert.Contains("not a string", exception.Message);
	}

	// ── Overload resolution: object and Nullable ─────────────────────────

	[Fact]
	public void Overloads_NumberMatchesObjectAndNullable()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "o", new Overloads());

		Assert.Equal("int", state.Execute("return o:Pick(5)").FirstValue().Str());
		Assert.Equal("object", state.Execute("return o:Pick('x')").FirstValue().Str());
		Assert.Equal("object", state.Execute("return o:Any(5)").FirstValue().Str());
		Assert.Equal("value:5", state.Execute("return o:Maybe(5)").FirstValue().Str());
		Assert.Equal("text:abc", state.Execute("return o:Maybe('abc')").FirstValue().Str());
		Assert.Equal("value:5", state.Execute("return o:Single(5)").FirstValue().Str());
		Assert.Equal("nil", state.Execute("return o:Single(nil)").FirstValue().Str());
	}

	// ── ref / out ────────────────────────────────────────────────────────

	[Fact]
	public void RefOut_ReturnsValuesToLua()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "r", new RefOut());

		var parsed = state.Execute("return r:TryParse('42')");
		Assert.Equal(2, parsed.Length);
		Assert.True(parsed[0].Bool());
		Assert.Equal(42.0, parsed[1].Number());

		var bumped = state.Execute("return r:Bump(10)");
		Assert.Equal(2, bumped.Length);
		Assert.Equal(110.0, bumped[0].Number());
		Assert.Equal(11.0, bumped[1].Number());
	}

	// ── ValueTask ────────────────────────────────────────────────────────

	[Fact]
	public async Task ValueTask_IsAwaited()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "a", new Awaitable());

		var computed = await state.ExecuteAsync("return await a:ComputeAsync()");
		Assert.Equal(42.0, computed.FirstValue().Number());

		var pending = await state.ExecuteAsync("return await a.Pending");
		Assert.Equal(7.0, pending.FirstValue().Number());
	}

	// ── Tuples ───────────────────────────────────────────────────────────

	[Fact]
	public void Tuple_ReturnsMultipleValues()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "a", new Awaitable());

		var pair = state.Execute("return a:Pair()");
		Assert.Equal(2, pair.Length);
		Assert.Equal(5.0, pair[0].Number());
		Assert.Equal("five", pair[1].Str());

		var classPair = state.Execute("return a:ClassPair()");
		Assert.Equal(2, classPair.Length);
		Assert.Equal(6.0, classPair[0].Number());
		Assert.Equal("six", classPair[1].Str());

		var nested = state.Execute("return a:Nested()");
		Assert.Equal(3, nested.Length);
		Assert.Equal(1.0, nested[0].Number());
		Assert.Equal(2.0, nested[1].Number());
		Assert.Equal(3.0, nested[2].Number());
	}

	[Fact]
	public async Task Tuple_FromAsync_ReturnsMultipleValues()
	{
		var state = CreateState();
		UserDataMetatableGenerator.RegisterObject(state, "a", new Awaitable());

		var pair = await state.ExecuteAsync("return await a:PairAsync()");
		Assert.Equal(2, pair.Length);
		Assert.Equal(8.0, pair[0].Number());
		Assert.Equal("eight", pair[1].Str());
	}
}
