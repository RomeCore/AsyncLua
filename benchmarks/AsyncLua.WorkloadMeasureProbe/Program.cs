using System.Diagnostics;
using System.Runtime.CompilerServices;
using AsyncLua;
using AsyncLua.Values;

var state = new LuaState().LoadDefaultLibraries();

void Dump(string code, string sourceName)
{
	Console.WriteLine(state.Compile(code, sourceName).Prototype.Disassemble());
}

Dump("""
	print("Hello, world!")
	""", "hello world");

var snippets = new (string Name, string Code)[]
{
	("locals_and_assign", """
		local a = 1
		local b = a + 2
		a = b
		local c, d = 10, 20
		"""),

	("table_ctor", """
		local t = { 1, 2, 3 }
		local u = { x = 1, y = 2 }
		local m = { [1] = "a", k = v }
		"""),

	("table_fields_locals", """
		local x = 10
		local y = 20
		local t = { x, y, sum = x + y, [x] = y }
		"""),

	("index_get_set", """
		local t = {}
		local x = t[1]
		local y = t[k]
		local z = t.name
		t[1] = x
		t[k] = y
		t.name = z
		"""),

	("index_chain", """
		local t = { a = { b = 1 } }
		local x = t.a.b
		t.a.b = 2
		local y = t[k][j]
		"""),

	("binary_consts", """
		local x = 10
		local a = x + 1
		local b = 2 + x
		local c = 3 + 4
		local d = x % 3
		local e = -x
		local f = #x
		local g = not x
		"""),

	("compare_logic", """
		local a, b = 1, 2
		local x = a == 0
		local y = a < b
		local z = a >= b
		local w = a ~= b
		local p = a and b or 0
		"""),

	("if_elseif", """
		local x = 5
		if x > 10 then
			print("big")
		elseif x > 0 then
			print("small")
		else
			print("neg")
		end
		"""),

	("for_numeric", """
		local n = 10
		for i = 1, n do
			print(i)
		end
		for j = 10, 1, -2 do
			print(j)
		end
		"""),

	("while_repeat", """
		local i = 0
		while i < 10 do
			i = i + 1
		end
		repeat
			i = i - 1
		until i == 0
		"""),

	("generic_for", """
		local t = { 1, 2, 3 }
		for i, v in ipairs(t) do
			print(i, v)
		end
		for k, v in pairs(t) do
			print(k, v)
		end
		"""),

	("calls", """
		local a = f(1, 2)
		local b = g()
		local c = obj:method(3)
		print("x", a)
		"""),

	("call_args_locals", """
		local x = 1
		local y = 2
		local z = f(x, y)
		local w = f(x + y, 3)
		local q = obj:method(x)
		"""),

	("multiret", """
		local a, b = f()
		local c, d = 1, 2
		print(a, b)
		a, b = b, a
		"""),

	("augassign", """
		local x = 1
		x += 2
		x *= 3
		x -= 1
		local t = {}
		t[1] += 5
		t.k -= 2
		"""),

	("closure", """
		local x = 1
		local function inc()
			x = x + 1
			return x
		end
		local f = function(y) return x + y end
		print(inc(), f(2))
		"""),

	("string_concat", """
		local a = "x"
		local b = "y"
		local c = a .. b
		local d = a .. "!"
		local e = "a" .. "b"
		"""),

	("return_values", """
		local function f()
			return 1, 2, 3
		end
		local function g()
			return f()
		end
		local a = f()
		return a
		"""),

	("append_loop_probe", """
		local iterations = 10000000
		local t = {}
		for i = 1, iterations do
			t[#t + 1] = i
			if i % 1000000 == 0 then
				tick(i)
			end
		end
		print("Finished")
		"""),
};

foreach (var (name, code) in snippets)
	Dump(code, name);

var stopwatch = Stopwatch.StartNew();

// Host-side clock so every run reports its own timings, whatever launched it.
state.SetGlobal("tick", new LuaCallbackFunction(
	(ctx, args) =>
	{
		double iteration = 0;
		if (args.Length > 0)
			args[0].TryToNumber(out iteration);
		Console.WriteLine($"Iteration: {iteration}  at {stopwatch.Elapsed.TotalSeconds:F2} s");
		return [new LuaValue(stopwatch.Elapsed.TotalSeconds)];
	}, "tick"));

var c = state.Compile("""
	local iterations = 10000000
	local t = {}
	
	for i = 1, iterations do
	  t[#t + 1] = i
	  if i % 1000000 == 0 then
	    tick(i)
	  end
	end
	
	print("Finished")
	""", sourceName: "10M iterations");

Console.WriteLine(c.Prototype.Disassemble());
Console.WriteLine($"LuaValue size: {Unsafe.SizeOf<LuaValue>()} bytes");
await c.ExecuteAsync();

stopwatch.Stop();
Console.WriteLine($"TOTAL: {stopwatch.Elapsed.TotalSeconds:F2} s");
