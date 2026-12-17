namespace AsyncLua.Values
{
	/// <summary>
	/// The Lua metamethod names - the keys a metatable uses to define operator overloading
	/// and type behaviour.
	/// </summary>
	/// <remarks>
	/// Each member is a ready-made <see cref="LuaValue"/> key, so a metatable can be an ordinary
	/// <see cref="LuaTable"/>: <c>metatable.Get(LuaMetatableEvent.Index)</c> reads <c>__index</c>
	/// and any other key the table carries is left untouched.
	/// </remarks>
	public static class LuaMetatableEvent
	{
		// Arithmetic

		/// <summary>The addition (<c>+</c>) metamethod: <c>__add</c>.</summary>
		public static readonly LuaValue Add = new LuaValue("__add");

		/// <summary>The subtraction (<c>-</c>) metamethod: <c>__sub</c>.</summary>
		public static readonly LuaValue Sub = new LuaValue("__sub");

		/// <summary>The multiplication (<c>*</c>) metamethod: <c>__mul</c>.</summary>
		public static readonly LuaValue Mul = new LuaValue("__mul");

		/// <summary>The division (<c>/</c>) metamethod: <c>__div</c>.</summary>
		public static readonly LuaValue Div = new LuaValue("__div");

		/// <summary>The modulo (<c>%</c>) metamethod: <c>__mod</c>.</summary>
		public static readonly LuaValue Mod = new LuaValue("__mod");

		/// <summary>The exponentiation (<c>^</c>) metamethod: <c>__pow</c>.</summary>
		public static readonly LuaValue Pow = new LuaValue("__pow");

		/// <summary>The negation (unary <c>-</c>) metamethod: <c>__unm</c>.</summary>
		public static readonly LuaValue Unm = new LuaValue("__unm");

		/// <summary>The floor division (<c>//</c>) metamethod: <c>__idiv</c>.</summary>
		public static readonly LuaValue IDiv = new LuaValue("__idiv");

		// Bitwise

		/// <summary>The bitwise AND (<c>&amp;</c>) metamethod: <c>__band</c>.</summary>
		public static readonly LuaValue BAnd = new LuaValue("__band");

		/// <summary>The bitwise OR (<c>|</c>) metamethod: <c>__bor</c>.</summary>
		public static readonly LuaValue BOr = new LuaValue("__bor");

		/// <summary>The bitwise XOR (<c>~</c>) metamethod: <c>__bxor</c>.</summary>
		public static readonly LuaValue BXor = new LuaValue("__bxor");

		/// <summary>The bitwise NOT (unary <c>~</c>) metamethod: <c>__bnot</c>.</summary>
		public static readonly LuaValue BNot = new LuaValue("__bnot");

		/// <summary>The left shift (<c>&lt;&lt;</c>) metamethod: <c>__shl</c>.</summary>
		public static readonly LuaValue ShL = new LuaValue("__shl");

		/// <summary>The right shift (<c>&gt;&gt;</c>) metamethod: <c>__shr</c>.</summary>
		public static readonly LuaValue ShR = new LuaValue("__shr");

		// Relational / Misc

		/// <summary>The concatenation (<c>..</c>) metamethod: <c>__concat</c>.</summary>
		public static readonly LuaValue Concat = new LuaValue("__concat");

		/// <summary>The length (<c>#</c>) metamethod: <c>__len</c>.</summary>
		public static readonly LuaValue Len = new LuaValue("__len");

		/// <summary>The equality (<c>==</c>) metamethod: <c>__eq</c>.</summary>
		public static readonly LuaValue Eq = new LuaValue("__eq");

		/// <summary>The less-than (<c>&lt;</c>) metamethod: <c>__lt</c>.</summary>
		public static readonly LuaValue Lt = new LuaValue("__lt");

		/// <summary>The less-than-or-equal (<c>&lt;=</c>) metamethod: <c>__le</c>.</summary>
		public static readonly LuaValue Le = new LuaValue("__le");

		// Table / Object access

		/// <summary>The indexing (<c>t[k]</c>) metamethod: <c>__index</c>.</summary>
		public static readonly LuaValue Index = new LuaValue("__index");

		/// <summary>The new-index (<c>t[k] = v</c>) metamethod: <c>__newindex</c>.</summary>
		public static readonly LuaValue NewIndex = new LuaValue("__newindex");

		// Callable

		/// <summary>The call (<c>f(...)</c>) metamethod: <c>__call</c>.</summary>
		public static readonly LuaValue Call = new LuaValue("__call");

		// AsyncLua extensions

		/// <summary>The <c>await</c> operator metamethod: <c>__await</c>.</summary>
		public static readonly LuaValue Await = new LuaValue("__await");

		// Introspection

		/// <summary>The <c>tostring()</c> metamethod: <c>__tostring</c>.</summary>
		public static new readonly LuaValue ToString = new LuaValue("__tostring");

		/// <summary>The <c>tonumber()</c> metamethod: <c>__tonumber</c>.</summary>
		public static readonly LuaValue ToNumber = new LuaValue("__tonumber");

		/// <summary>The garbage-collector finalizer metamethod: <c>__gc</c>.</summary>
		public static readonly LuaValue GC = new LuaValue("__gc");

		/// <summary>The weak-reference mode metamethod: <c>__mode</c>.</summary>
		public static readonly LuaValue Mode = new LuaValue("__mode");

		/// <summary>The metatable protection metamethod: <c>__metatable</c>.</summary>
		public static readonly LuaValue MetaTable = new LuaValue("__metatable");

		/// <summary>The name metamethod (for error messages and introspection): <c>__name</c>.</summary>
		public static readonly LuaValue Name = new LuaValue("__name");

		/// <summary>The <c>pairs()</c> iterator metamethod: <c>__pairs</c>.</summary>
		public static readonly LuaValue Pairs = new LuaValue("__pairs");

		/// <summary>The to-be-closed variable metamethod: <c>__close</c>.</summary>
		public static readonly LuaValue Close = new LuaValue("__close");
	}
}
