using System;
using System.Threading.Tasks;
using AsyncLua.Values;

namespace AsyncLua.Libraries
{
	/// <summary>
	/// Implements the standard Lua <c>coroutine</c> library with functions for
	/// creating, resuming, and yielding coroutines.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This library provides cooperative multitasking via async-handshake coroutines.
	/// Coroutines are <see cref="LuaThread"/> values that use
	/// <see cref="TaskCompletionSource{T}"/> pairs for yield/resume:
	/// </para>
	/// <list type="bullet">
	///   <item><description><c>coroutine.create(f)</c> — creates a suspended coroutine from a function.</description></item>
	///   <item><description><c>coroutine.resume(co, ...)</c> — starts or resumes a coroutine (must be awaited!).</description></item>
	///   <item><description><c>coroutine.yield(...)</c> — suspends the current coroutine (must be awaited!).</description></item>
	///   <item><description><c>coroutine.status(co)</c> — returns "suspended", "running", "normal" or "dead".</description></item>
	///   <item><description><c>coroutine.wrap(f)</c> — returns an async function that resumes the coroutine.</description></item>
	///   <item><description><c>coroutine.running()</c> — returns the currently running coroutine and a boolean.</description></item>
	///   <item><description><c>coroutine.isyieldable([co])</c> — checks whether a coroutine can yield.</description></item>
	///   <item><description><c>coroutine.close(co)</c> — closes a coroutine, putting it in the dead state.</description></item>
	/// </list>
	/// <para>
	/// <code>
	/// local co = coroutine.create(async function()
	///     local x = await coroutine.yield_async(10)
	///     return x + 20
	/// end)
	/// local ok, y = await coroutine.resume_async(co)    -- y = 10
	/// local ok, r = await coroutine.resume_async(co, 100) -- r = 120
	/// </code>
	/// </para>
	/// </remarks>
	public sealed class CoroutineLibrary : LuaTableBaseLibrary
	{
		/// <summary>
		/// Gets the namespace name <c>"coroutine"</c>.
		/// </summary>
		public override string Namespace => "coroutine";

		/// <summary>
		/// Populates the coroutine table with functions.
		/// </summary>
		protected override void PopulateTable(LuaState state, LuaTable table)
		{
			// All methods that interact with the yield/resume handshake
			// use AsyncCallbackDelegate because they call async methods.
			table.Set(new LuaValue("create"), new LuaCallbackFunction(Create, "coroutine.create"));
			table.Set(new LuaValue("resume"), new LuaCallbackFunction(
				new LuaCallbackFunction.AsyncCallbackDelegate(ResumeAsync), "coroutine.resume", isAsync: false));
			table.Set(new LuaValue("resume_async"), new LuaCallbackFunction(
				new LuaCallbackFunction.AsyncCallbackDelegate(ResumeAsync), "coroutine.resume_async", isAsync: true));
			table.Set(new LuaValue("yield"), new LuaCallbackFunction(
				new LuaCallbackFunction.AsyncCallbackDelegate(YieldAsync), "coroutine.yield", isAsync: false));
			table.Set(new LuaValue("yield_async"), new LuaCallbackFunction(
				new LuaCallbackFunction.AsyncCallbackDelegate(YieldAsync), "coroutine.yield_async", isAsync: true));
			table.Set(new LuaValue("status"), new LuaCallbackFunction(Status, "coroutine.status"));
			table.Set(new LuaValue("wrap"), new LuaCallbackFunction(
				new LuaCallbackFunction.AsyncCallbackDelegate(WrapAsync), "coroutine.wrap"));
			table.Set(new LuaValue("running"), new LuaCallbackFunction(Running, "coroutine.running"));
			table.Set(new LuaValue("isyieldable"), new LuaCallbackFunction(IsYieldable, "coroutine.isyieldable"));
			table.Set(new LuaValue("close"), new LuaCallbackFunction(Close, "coroutine.close"));
		}

		private static LuaValue[] Create(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0 || !args[0].TryGetFunction(out var func))
				return [LuaValue.Nil, new LuaValue(
					"bad argument #1 to 'create' (function expected)")];

			var thread = new LuaThread(func);
			return [thread];
		}

		private static async Task<LuaValue[]> ResumeAsync(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0 || !args[0].TryGetThread(out var thread))
				return [LuaValue.Nil, new LuaValue(
					"bad argument #1 to 'resume' (thread expected)")];

			// Collect extra arguments (after the thread).
			var resumeArgs = new LuaValue[args.Length - 1];
			for (int i = 1; i < args.Length; i++)
				resumeArgs[i - 1] = args[i];

			return await thread.ResumeAsync(ctx, resumeArgs);
		}

		private static async Task<LuaValue[]> YieldAsync(LuaCallingContext ctx, LuaValue[] args)
		{
			var current = LuaThread.Current.Value;
			if (current == null)
				throw new LuaRuntimeException("no coroutine to yield");

			var nextArgs = await current.YieldAsync(args);
			return nextArgs;
		}

		private static LuaValue[] Status(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0 || !args[0].TryGetThread(out var thread))
				return [new LuaValue("dead")];

			var status = thread.Status switch
			{
				LuaThreadStatus.Suspended => "suspended",
				LuaThreadStatus.Running => "running",
				LuaThreadStatus.Normal => "normal",
				LuaThreadStatus.Dead => "dead",
				_ => "dead"
			};

			return [new LuaValue(status)];
		}

		private static async Task<LuaValue[]> WrapAsync(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0 || !args[0].TryGetFunction(out var func))
				return [LuaValue.Nil];

			var thread = new LuaThread(func);

			// Returns a callback function that resumes the thread.
			var wrapper = new LuaCallbackFunction(
				new LuaCallbackFunction.AsyncCallbackDelegate(async (ctx2, wrapArgs) =>
				{
					var result = await thread.ResumeAsync(ctx2, wrapArgs);
					if (result.Length > 0 && result[0].TryGetBoolean(out var ok) && !ok)
					{
						var err = result.Length > 1 ? result[1].ToString() : "unknown error";
						throw new LuaRuntimeException(err);
					}
					// Strip the boolean status; return only the values.
					var valueCount = result.Length - 1;
					var values = new LuaValue[valueCount];
					for (int i = 0; i < valueCount; i++)
						values[i] = result[i + 1];
					return values;
				}), "coroutine.wrap");

			return [wrapper];
		}

		private static LuaValue[] Running(LuaCallingContext ctx, LuaValue[] args)
		{
			var current = LuaThread.Current.Value;
			if (current == null)
			{
				// No coroutine is running; return nil and false (not the main thread).
				return [LuaValue.Nil, LuaValue.False];
			}
			// Return the running coroutine with isMain = false (we don't expose the main thread).
			return [current, LuaValue.False];
		}

		private static LuaValue[] IsYieldable(LuaCallingContext ctx, LuaValue[] args)
		{
			LuaThread? co;

			if (args.Length == 0)
			{
				// Default to the current running coroutine.
				co = LuaThread.Current.Value;
			}
			else if (args[0].TryGetThread(out var t))
			{
				co = t;
			}
			else
			{
				return [LuaValue.False];
			}

			// A coroutine is yieldable if it is running (not dead, not suspended, not normal).
			bool yieldable = co != null && co.Status == LuaThreadStatus.Running;
			return [LuaValue.FromBoolean(yieldable)];
		}

		private static LuaValue[] Close(LuaCallingContext ctx, LuaValue[] args)
		{
			if (args.Length == 0 || !args[0].TryGetThread(out var thread))
				return [LuaValue.Nil, new LuaValue(
					"bad argument #1 to 'close' (thread expected)")];

			switch (thread.Status)
			{
				case LuaThreadStatus.Suspended:
				case LuaThreadStatus.Dead:
					// Close the coroutine: mark as dead.
					thread.Close();
					return [LuaValue.True];

				case LuaThreadStatus.Normal:
					return [LuaValue.False, new LuaValue(
						"cannot close a normal coroutine")];

				case LuaThreadStatus.Running:
					// Check if this is the main thread (we don't expose it, so it's an error).
					return [LuaValue.False, new LuaValue(
						"cannot close running coroutine")];

				default:
					return [LuaValue.False, new LuaValue(
						"cannot close coroutine")];
			}
		}
	}
}
