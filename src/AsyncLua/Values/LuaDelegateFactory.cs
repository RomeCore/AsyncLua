using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading.Tasks;

namespace AsyncLua.Values
{
	/// <summary>
	/// Wraps a Lua function into a CLR delegate, so a script can pass a callback where a method expects a delegate.
	/// </summary>
	/// <remarks>
	/// The delegate arguments are converted to Lua values and the first result is converted back to the delegate's
	/// return type. A delegate returning <see cref="Task"/> or <c>Task&lt;T&gt;</c> awaits the Lua function instead
	/// of blocking; every other delegate blocks on the function's task - a synchronous CLR callback has no other way
	/// to get the value. <c>ref</c>/<c>out</c> delegate parameters are not supported.
	/// </remarks>
	public static class LuaDelegateFactory
	{
		private static readonly MethodInfo _invokeSync =
			typeof(LuaDelegateFactory).GetMethod(nameof(InvokeSync), BindingFlags.NonPublic | BindingFlags.Static)!;

		private static readonly MethodInfo _invokeTask =
			typeof(LuaDelegateFactory).GetMethod(nameof(InvokeTask), BindingFlags.NonPublic | BindingFlags.Static)!;

		private static readonly MethodInfo _invokeTaskOfT =
			typeof(LuaDelegateFactory).GetMethod(nameof(InvokeTaskOfT), BindingFlags.NonPublic | BindingFlags.Static)!;

		/// <summary>
		/// Creates a delegate of <paramref name="delegateType"/> backed by <paramref name="function"/>.
		/// </summary>
		/// <param name="delegateType">The CLR delegate type the caller expects.</param>
		/// <param name="context">The Lua calling context the function runs with.</param>
		/// <param name="function">The Lua function to call.</param>
		/// <returns>The delegate.</returns>
		/// <exception cref="LuaRuntimeException">The type is not a delegate or there is no calling context.</exception>
		public static Delegate Create(Type delegateType, LuaCallingContext? context, LuaFunction function)
		{
			if (context is null)
				throw new LuaRuntimeException($"Cannot convert a Lua function to '{delegateType.Name}': no Lua calling context.");

			var invoke = delegateType.GetMethod("Invoke")
				?? throw new LuaRuntimeException($"'{delegateType.Name}' is not a delegate type.");

			var parameters = invoke.GetParameters();
			var expressionParameters = parameters
				.Select(p => Expression.Parameter(p.ParameterType, p.Name))
				.ToArray();
			var luaArguments = Expression.NewArrayInit(
				typeof(object),
				expressionParameters.Select(p => (Expression)Expression.Convert(p, typeof(object))));
			var contextExpression = Expression.Constant(context, typeof(LuaCallingContext));
			var functionExpression = Expression.Constant(function, typeof(LuaFunction));

			var returnType = invoke.ReturnType;
			Expression body;
			if (returnType == typeof(void))
			{
				var call = Expression.Call(_invokeSync, contextExpression, functionExpression,
					Expression.Constant(returnType, typeof(Type)), luaArguments);
				body = Expression.Block(call, Expression.Empty());
			}
			else if (returnType == typeof(Task))
			{
				body = Expression.Call(_invokeTask, contextExpression, functionExpression, luaArguments);
			}
			else if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
			{
				var resultType = returnType.GetGenericArguments()[0];
				body = Expression.Call(_invokeTaskOfT.MakeGenericMethod(resultType),
					contextExpression, functionExpression, luaArguments);
			}
			else
			{
				var call = Expression.Call(_invokeSync, contextExpression, functionExpression,
					Expression.Constant(returnType, typeof(Type)), luaArguments);
				body = Expression.Convert(call, returnType);
			}

			return Expression.Lambda(delegateType, body, expressionParameters).Compile();
		}

		private static LuaValue[] ToLuaArguments(object?[] args)
		{
			var luaArguments = new LuaValue[args.Length];
			for (int i = 0; i < args.Length; i++)
				luaArguments[i] = LuaValueConverter.ToLuaValue(args[i]);
			return luaArguments;
		}

		private static object? InvokeSync(LuaCallingContext context, LuaFunction function, Type returnType, object?[] args)
		{
			var results = function.InvokeAsync(context, ToLuaArguments(args)).GetAwaiter().GetResult();
			if (returnType == typeof(void))
				return null;

			if (results.Length > 0)
				return results[0].ToClrObject(returnType, context);

			return returnType.IsValueType ? Activator.CreateInstance(returnType) : null;
		}

		private static Task InvokeTask(LuaCallingContext context, LuaFunction function, object?[] args) =>
			InvokeTaskCore(context, function, args);

		private static async Task InvokeTaskCore(LuaCallingContext context, LuaFunction function, object?[] args)
		{
			await function.InvokeAsync(context, ToLuaArguments(args)).ConfigureAwait(false);
		}

		private static Task<T> InvokeTaskOfT<T>(LuaCallingContext context, LuaFunction function, object?[] args) =>
			InvokeTaskOfTCore<T>(context, function, args);

		private static async Task<T> InvokeTaskOfTCore<T>(LuaCallingContext context, LuaFunction function, object?[] args)
		{
			var results = await function.InvokeAsync(context, ToLuaArguments(args)).ConfigureAwait(false);
			var converted = results.Length > 0 ? results[0].ToClrObject(typeof(T), context) : null;
			return converted is T value ? value : default!;
		}
	}
}
