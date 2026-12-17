using System;
using System.Runtime.CompilerServices;

namespace AsyncLua.Values
{
	/// <summary>
	/// The base class for Lua values that live on the heap: tables, functions, userdata and threads.
	/// </summary>
	/// <remarks>
	/// A <see cref="LuaValue"/> struct carries these objects as its reference payload. What they share
	/// besides identity is the metatable, which only a reference object can carry; scalars use the
	/// per-type metatables kept on the <see cref="LuaState"/>.
	/// </remarks>
	public abstract class LuaObject
	{
		private LuaTable? _metatable;

		/// <summary>
		/// Gets the Lua type tag of this object.
		/// </summary>
		public abstract LuaType Type { get; }

		/// <summary>
		/// Gets the Lua type name as returned by the <c>type()</c> function.
		/// </summary>
		public abstract string TypeName { get; }

		/// <summary>
		/// Gets or sets the metatable attached to this object.
		/// </summary>
		public LuaTable? Metatable
		{
			get => _metatable;
			set => _metatable = value;
		}

		/// <inheritdoc />
		public override string ToString() => $"{TypeName}: {RuntimeHelpers.GetHashCode(this):X}";

		/// <inheritdoc />
		public override bool Equals(object? obj) => ReferenceEquals(this, obj);

		/// <inheritdoc />
		public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);
	}
}
