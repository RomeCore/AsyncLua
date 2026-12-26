using System;

namespace AsyncLua.Values
{
	/// <summary>
	/// Which userdata surfaces a static member belongs to.
	/// </summary>
	public enum LuaStaticSurface
	{
		/// <summary>
		/// The member is reachable both on the static type object and on an instance userdata (the default).
		/// </summary>
		Both = 0,

		/// <summary>
		/// The member is reachable on the static type object only and is hidden from instance userdata.
		/// </summary>
		Static = 1,
	}

	/// <summary>
	/// Declares which userdata surfaces a static member belongs to, for example
	/// <c>[LuaStatic(LuaStaticSurface.Static)]</c> on a static factory that should not appear on instances.
	/// </summary>
	/// <remarks>
	/// A static member without the attribute (or with <see cref="LuaStaticSurface.Both"/>) is reachable both on the
	/// static type object (<see cref="UserDataMetatableGenerator.CreateStaticObject"/>) and on instance userdata.
	/// <see cref="LuaStaticSurface.Static"/> hides the member from instance userdata. The attribute applies to static
	/// members only; applying it to an instance member throws when the metatable is generated.
	/// </remarks>
	[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Event)]
	public sealed class LuaStaticAttribute : Attribute
	{
		/// <summary>
		/// Initializes a new instance of the <see cref="LuaStaticAttribute"/> class.
		/// </summary>
		/// <param name="surface">The surfaces the static member belongs to.</param>
		public LuaStaticAttribute(LuaStaticSurface surface = LuaStaticSurface.Both)
		{
			Surface = surface;
		}

		/// <summary>
		/// Gets the surfaces the static member belongs to.
		/// </summary>
		public LuaStaticSurface Surface { get; }
	}
}
