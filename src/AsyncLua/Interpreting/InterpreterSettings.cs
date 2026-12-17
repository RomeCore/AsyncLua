using AsyncLua.Compiling;

namespace AsyncLua.Interpreting
{
	/// <summary>
	/// Configuration options for the AsyncLua interpreter.
	/// </summary>
	public class InterpreterSettings
	{
		/// <summary>
		/// Maximum call stack depth. Defaults to <see cref="AsyncLuaInterpreter.DefaultMaxStackSize"/>.
		/// </summary>
		public int MaxStackSize { get; set; } = AsyncLuaInterpreter.DefaultMaxStackSize;

		public InterpreterSettings Clone()
		{
			return new InterpreterSettings
			{
				MaxStackSize = this.MaxStackSize,
			};
		}
	}
}
