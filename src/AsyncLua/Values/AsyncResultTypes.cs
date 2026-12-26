using System;
using System.Reflection;
using System.Threading.Tasks;

namespace AsyncLua.Values
{
	/// <summary>
	/// Recognises the CLR awaitable result types (Task, Task&lt;T&gt;, ValueTask, ValueTask&lt;T&gt;) the generator
	/// awaits and turns into Lua values.
	/// </summary>
	/// <remarks>
	/// ValueTask lives in an extra package on netstandard2.0, so it is reached by reflection and never named in the
	/// code - the library keeps the framework's type identity without taking a dependency on it.
	/// </remarks>
	public static class AsyncResultTypes
	{
		/// <summary>
		/// Determines whether the type is <see cref="Task"/> or <c>Task&lt;T&gt;</c>.
		/// </summary>
		/// <param name="type">The declared return type.</param>
		public static bool IsTask(Type type) =>
			type == typeof(Task)
			|| (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>));

		/// <summary>
		/// Determines whether the type is <c>ValueTask</c> or <c>ValueTask&lt;T&gt;</c>.
		/// </summary>
		/// <param name="type">The declared return type.</param>
		public static bool IsValueTask(Type type) =>
			type.FullName == "System.Threading.Tasks.ValueTask"
			|| (type.IsGenericType && type.GetGenericTypeDefinition().FullName == "System.Threading.Tasks.ValueTask`1");

		/// <summary>
		/// Determines whether the type is an awaitable result the generator awaits.
		/// </summary>
		/// <param name="type">The declared return type.</param>
		public static bool IsAsync(Type type) => IsTask(type) || IsValueTask(type);

		/// <summary>
		/// Determines whether an awaitable return type carries no value: <c>void</c>, <see cref="Task"/> or
		/// <c>ValueTask</c>.
		/// </summary>
		/// <param name="type">The declared return type.</param>
		public static bool ReturnsNoValue(Type type) =>
			type == typeof(void) || type == typeof(Task) || (IsValueTask(type) && !type.IsGenericType);

		/// <summary>
		/// Reads the task an awaitable value stands for: a <see cref="Task"/> as it is, a ValueTask through its
		/// <c>AsTask()</c> method, and <see langword="null"/> when the value is neither.
		/// </summary>
		/// <param name="result">The value a method returned.</param>
		public static Task? AsTask(object? result)
		{
			if (result is Task task)
				return task;

			if (result is null)
				return null;

			var type = result.GetType();
			if (!IsValueTask(type))
				return null;

			return type.GetMethod("AsTask", BindingFlags.Public | BindingFlags.Instance)?.Invoke(result, null) as Task;
		}

		/// <summary>
		/// Reads the result of a completed awaitable task, or <see langword="null"/> for a task without one.
		/// </summary>
		/// <param name="task">The completed task.</param>
		public static object? GetResult(Task task)
		{
			var type = task.GetType();
			if (!type.IsGenericType)
				return null;

			return type.GetProperty("Result")?.GetValue(task);
		}
	}
}
