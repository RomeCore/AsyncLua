using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace AsyncLua.Values
{
	/// <summary>
	/// Represents a callable Lua function. This is the abstract base class for both
	/// C# callbacks (<see cref="LuaCallbackFunction"/>) and compiled Lua closures
	/// (<see cref="LuaNativeFunction"/>). The functions can be marked as asynchronous
	/// by using the <see langword="async"/> keyword in their definition or <c>isAsync</c>
	/// parameter for C# callbacks. When functions is asynchronous, they will be executed
	/// in separate interpreter and a task value will be returned.
	/// </summary>
	public abstract class LuaFunction : LuaObject
	{
		/// <inheritdoc />
		public override LuaType Type => LuaType.Function;

		/// <inheritdoc />
		public override string TypeName => "function";

		/// <summary>
		/// Determines whether this function is asynchronous.
		/// </summary>
		public abstract bool IsAsync { get; }

		/// <summary>
		/// Invokes the function asynchronously with the specified arguments.
		/// </summary>
		/// <param name="context">The calling context, providing access to the Lua runtime.</param>
		/// <param name="args">The arguments passed to the function. Never <see langword="null"/>.</param>
		/// <returns>A task that resolves to the function's return values.</returns>
		public abstract Task<LuaValue[]> InvokeAsync(LuaCallingContext context, params LuaValue[] args);

		/// <summary>
		/// Invokes the function synchronously. Blocks until the result is available.
		/// For async-native implementations, this may block a thread.
		/// </summary>
		/// <param name="context">The calling context, providing access to the Lua runtime.</param>
		/// <param name="args">The arguments passed to the function. Never <see langword="null"/>.</param>
		/// <returns>The function's return values.</returns>
		public LuaValue[] Invoke(LuaCallingContext context, params LuaValue[] args)
		{
			return InvokeAsync(context, args).GetAwaiter().GetResult();
		}

		/// <inheritdoc />
		public override string ToString() => $"function: {RuntimeHelpers.GetHashCode(this):X}";
	}
}
