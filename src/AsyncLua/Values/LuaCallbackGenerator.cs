using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace AsyncLua.Values
{
	/// <summary>
	/// Builds <see cref="LuaFunction"/> callbacks from CLR delegates and method groups: argument conversion, overload
	/// resolution, async awaiting, tuple decomposition and <c>ref</c>/<c>out</c> results.
	/// </summary>
	/// <remarks>
	/// This is the machinery behind a userdata method lookup, exposed for the host that wants a callable value without
	/// a userdata in between - a Lua API part handing a C# callback to a script, for example.
	/// </remarks>
	public static class LuaCallbackGenerator
	{
		/// <summary>
		/// Wraps a CLR delegate into a Lua function.
		/// </summary>
		/// <param name="delegation">The delegate to call; a multicast delegate invokes its whole invocation list.</param>
		/// <returns>A Lua function whose arguments are converted to the delegate's parameters.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="delegation"/> is <see langword="null"/>.</exception>
		public static LuaFunction Create(Delegate delegation)
		{
			if (delegation is null)
				throw new ArgumentNullException(nameof(delegation));

			var invoke = delegation.GetType().GetMethod("Invoke")
				?? throw new ArgumentException(
					$"'{delegation.GetType().Name}' is not a delegate type.", nameof(delegation));

			return CreateCallFunction(delegation, invoke, takeSelfFromUserData: false);
		}

		/// <summary>
		/// Builds a Lua function that calls one of the given methods on <paramref name="target"/>, resolving the
		/// overload from the Lua arguments.
		/// </summary>
		/// <param name="target">The object the methods run against; <see langword="null"/> when every method is static.</param>
		/// <param name="overloads">The candidate methods; at least one is required.</param>
		/// <returns>The Lua function.</returns>
		/// <exception cref="ArgumentException">
		/// No methods are given, a method is <see langword="null"/>, or an instance method has no target.
		/// </exception>
		public static LuaFunction Create(object? target, params MethodInfo[] overloads) =>
			CreateCore(target, overloads, takeSelfFromUserData: false);

		/// <summary>
		/// Builds the dispatcher a userdata metatable uses: the receiver may come from the first Lua argument (the
		/// userdata the member was read from), so both <c>obj:method(...)</c> and <c>obj.method(obj, ...)</c> work.
		/// </summary>
		/// <param name="target">The object the methods run against when the first Lua argument is not a receiver.</param>
		/// <param name="overloads">The candidate methods.</param>
		/// <returns>The Lua function.</returns>
		/// <remarks>
		/// The first Lua argument is treated as the receiver only when it is a userdata whose target fits the method:
		/// the method must be an instance method and its declaring type must be assignable from that target. A
		/// userdata that does not fit stays an ordinary argument, so <c>obj.method(otherUserdata, x)</c> is not
		/// swallowed and <c>obj.staticMethod(otherUserdata, x)</c> passes the userdata through. A fitting userdata is
		/// removed from the arguments and its target is the object the method runs on, so <paramref name="target"/>
		/// is only a fallback for a call that passes no fitting userdata first. That convention makes this dispatcher
		/// wrong for an ordinary callback whose first parameter is a userdata of a fitting type - use
		/// <see cref="Create(object?, MethodInfo[])"/> for those.
		/// </remarks>
		/// <exception cref="ArgumentException">
		/// <paramref name="overloads"/> is empty or holds a <see langword="null"/>.
		/// </exception>
		public static LuaFunction CreateMemberDispatcher(object? target, params MethodInfo[] overloads) =>
			CreateCore(target, overloads, takeSelfFromUserData: true);

		/// <summary>
		/// Builds a Lua function that constructs instances of the constructors' declaring type, resolving the overload
		/// from the Lua arguments, and returns the new object as its userdata.
		/// </summary>
		/// <param name="constructors">The candidate constructors; at least one is required.</param>
		/// <returns>The Lua function.</returns>
		/// <exception cref="ArgumentException">
		/// No constructors are given or a constructor is <see langword="null"/>.
		/// </exception>
		public static LuaFunction CreateConstructor(params ConstructorInfo[] constructors)
		{
			if (constructors is null || constructors.Length == 0)
				throw new ArgumentException("At least one constructor is required.", nameof(constructors));

			foreach (var constructor in constructors)
			{
				if (constructor is null)
					throw new ArgumentException("A constructor must not be null.", nameof(constructors));
			}

			var type = constructors[0].DeclaringType ?? typeof(object);

			return new LuaCallbackFunction((ctx, args) =>
			{
				try
				{
					var match = constructors.Length == 1
						? constructors[0]
						: ResolveConstructor(constructors, type, args);

					var callArgs = UserDataOverloadResolver.PrepareCallArguments(
						ctx, match, match.GetParameters(), args, 0);
					var instance = match.Invoke(callArgs);
					return [LuaValueConverter.ToLuaValue(instance)];
				}
				catch (TargetInvocationException tie)
				{
					throw new LuaRuntimeException($"Call error: {tie.InnerException?.Message ?? tie.Message}");
				}
				catch (Exception ex)
				{
					throw new LuaRuntimeException($"Call error: {ex.Message}");
				}
			}, $"{type.Name}.new");
		}

		/// <summary>
		/// Picks the constructor for the Lua arguments.
		/// </summary>
		/// <exception cref="LuaRuntimeException">No constructor matches the arguments.</exception>
		private static ConstructorInfo ResolveConstructor(ConstructorInfo[] constructors, Type type, LuaValue[] args)
		{
			var match = UserDataOverloadResolver.ResolveOverload(constructors, args, out _);
			if (match is not null)
				return match;

			var signatures = string.Join(", ", constructors.Select(constructor =>
				$"{type.Name}({string.Join(", ", constructor.GetParameters().Select(p => p.ParameterType.Name))})"));
			throw new LuaRuntimeException(
				$"No matching constructor for '{type.Name}' with {args.Length} argument(s).\n" +
				$"Available: {signatures}");
		}

		/// <summary>
		/// Turns the value a CLR method returned into the Lua results: <c>LuaValue[]</c> is multiple values, a tuple is
		/// decomposed into its members, anything else is one converted value.
		/// </summary>
		internal static LuaValue[] ConvertMethodResult(object? result)
		{
			if (result is LuaValue[] values)
				return values;

			if (LuaTuple.TryDecompose(result, out var tupleValues))
				return tupleValues;

			return [LuaValueConverter.ToLuaValue(result)];
		}

		/// <summary>
		/// Appends the values the call left in its <c>ref</c>/<c>out</c> parameters after the returned ones, so a
		/// method such as <c>TryGet(key, out value)</c> hands Lua both the verdict and the value.
		/// </summary>
		internal static LuaValue[] AppendByRefResults(MethodInfo method, object?[] callArgs, LuaValue[] results)
		{
			var parameters = method.GetParameters();
			List<LuaValue>? extra = null;

			for (int i = 0; i < parameters.Length; i++)
			{
				var parameter = parameters[i];
				if (!parameter.ParameterType.IsByRef || parameter.IsIn)
					continue;

				(extra ??= []).Add(LuaValueConverter.ToLuaValue(callArgs[i]));
			}

			if (extra is null || extra.Count == 0)
				return results;

			var combined = new LuaValue[results.Length + extra.Count];
			results.CopyTo(combined, 0);
			extra.CopyTo(combined, results.Length);
			return combined;
		}

		private static LuaFunction CreateCore(object? target, MethodInfo[] overloads, bool takeSelfFromUserData)
		{
			if (overloads is null || overloads.Length == 0)
				throw new ArgumentException("At least one method is required.", nameof(overloads));

			foreach (var method in overloads)
			{
				if (method is null)
					throw new ArgumentException("A method must not be null.", nameof(overloads));

				// A metatable dispatcher takes the receiver from the first Lua argument; a plain callback has no
				// such argument, so an instance method needs a target up front.
				if (!takeSelfFromUserData && !method.IsStatic && target is null)
					throw new ArgumentException(
						$"Method '{method.Name}' is an instance method and needs a target.", nameof(target));
			}

			if (overloads.Length == 1)
				return CreateCallFunction(target, overloads[0], takeSelfFromUserData);

			return CreateMethodDispatcher(target, overloads, takeSelfFromUserData);
		}

		private static LuaCallbackFunction CreateCallFunction(object? target, MethodInfo method, bool takeSelfFromUserData)
		{
			if (AsyncResultTypes.IsAsync(method.ReturnType))
			{
				return new LuaCallbackFunction(async (ctx, args) =>
				{
					try
					{
						var (resolvedTarget, argOffset) = ResolveTarget(target, method, args, takeSelfFromUserData);
						return await InvokeMethodAsync(ctx, resolvedTarget, method, args, argOffset);
					}
					catch (TargetInvocationException tie)
					{
						throw new LuaRuntimeException($"Call error: {tie.InnerException?.Message ?? tie.Message}");
					}
					catch (Exception ex)
					{
						throw new LuaRuntimeException($"Call error: {ex.Message}");
					}
				}, method.Name, isAsync: true);
			}

			return new LuaCallbackFunction((ctx, args) =>
			{
				try
				{
					var (resolvedTarget, argOffset) = ResolveTarget(target, method, args, takeSelfFromUserData);
					return InvokeMethodSync(ctx, resolvedTarget, method, args, argOffset);
				}
				catch (TargetInvocationException tie)
				{
					throw new LuaRuntimeException($"Call error: {tie.InnerException?.Message ?? tie.Message}");
				}
				catch (Exception ex)
				{
					throw new LuaRuntimeException($"Call error: {ex.Message}");
				}
			}, method.Name, isAsync: false);
		}

		private static LuaCallbackFunction CreateMethodDispatcher(object? target, MethodInfo[] methods, bool takeSelfFromUserData)
		{
			bool anyAsync = methods.Any(IsAsyncMethod);

			if (anyAsync)
			{
				return new LuaCallbackFunction(async (ctx, args) =>
				{
					try
					{
						var (match, resolvedTarget, argOffset) = ResolveInvocation(target, methods, args, takeSelfFromUserData);
						if (AsyncResultTypes.IsAsync(match.ReturnType))
							return await InvokeMethodAsync(ctx, resolvedTarget, match, args, argOffset);

						return InvokeMethodSync(ctx, resolvedTarget, match, args, argOffset);
					}
					catch (TargetInvocationException tie)
					{
						throw new LuaRuntimeException($"Call error: {tie.InnerException?.Message ?? tie.Message}");
					}
					catch (Exception ex)
					{
						throw new LuaRuntimeException($"Call error: {ex.Message}");
					}
				}, methods[0].Name, isAsync: true);
			}

			return new LuaCallbackFunction((ctx, args) =>
			{
				try
				{
					var (match, resolvedTarget, argOffset) = ResolveInvocation(target, methods, args, takeSelfFromUserData);
					return InvokeMethodSync(ctx, resolvedTarget, match, args, argOffset);
				}
				catch (TargetInvocationException tie)
				{
					throw new LuaRuntimeException($"Call error: {tie.InnerException?.Message ?? tie.Message}");
				}
				catch (Exception ex)
				{
					throw new LuaRuntimeException($"Call error: {ex.Message}");
				}
			}, methods[0].Name);
		}

		private static LuaValue[] InvokeMethodSync(
			LuaCallingContext ctx, object? target, MethodInfo method, LuaValue[] args, int argOffset)
		{
			var callArgs = UserDataOverloadResolver.PrepareCallArguments(
				ctx, method, method.GetParameters(), args, argOffset);
			var result = method.Invoke(target, callArgs);
			LuaValue[] results = AsyncResultTypes.ReturnsNoValue(method.ReturnType)
				? []
				: ConvertMethodResult(result);
			return AppendByRefResults(method, callArgs, results);
		}

		private static async Task<LuaValue[]> InvokeMethodAsync(
			LuaCallingContext ctx, object? target, MethodInfo method, LuaValue[] args, int argOffset)
		{
			var callArgs = UserDataOverloadResolver.PrepareCallArguments(
				ctx, method, method.GetParameters(), args, argOffset);
			var result = method.Invoke(target, callArgs);
			if (AsyncResultTypes.AsTask(result) is { } task)
			{
				await task.ConfigureAwait(false);
				LuaValue[] results = AsyncResultTypes.ReturnsNoValue(method.ReturnType)
					? []
					: ConvertMethodResult(AsyncResultTypes.GetResult(task));
				return AppendByRefResults(method, callArgs, results);
			}

			LuaValue[] immediate = AsyncResultTypes.ReturnsNoValue(method.ReturnType)
				? []
				: ConvertMethodResult(result);
			return AppendByRefResults(method, callArgs, immediate);
		}

		/// <summary>
		/// Resolves the overload and the receiver for one call of a member dispatcher.
		/// </summary>
		/// <remarks>
		/// A userdata first argument is tried as the receiver first (over the methods whose declaring type accepts its
		/// target); if no such method matches, the same arguments are tried as ordinary arguments with the fallback
		/// target. That is what keeps <c>obj.method(otherUserdata, x)</c> working: a method taking a userdata
		/// parameter is matched only on the second attempt.
		/// </remarks>
		/// <exception cref="LuaRuntimeException">No overload matches the arguments.</exception>
		private static (MethodInfo Match, object? Target, int ArgOffset) ResolveInvocation(
			object? fallbackTarget, MethodInfo[] methods, LuaValue[] args, bool takeSelfFromUserData)
		{
			if (takeSelfFromUserData && args.Length > 0 && args[0].TryGetUserData(out var ud))
			{
				var receiving = methods.Where(method => CanReceive(method, ud.Target)).ToArray();
				if (receiving.Length > 0)
				{
					var provided = args.Skip(1).ToArray();
					var match = UserDataOverloadResolver.ResolveOverload(receiving, provided, out _);
					if (match is not null)
						return (match, ud.Target, 1);
				}
			}

			var direct = UserDataOverloadResolver.ResolveOverload(methods, args, out _);
			if (direct is not null)
				return (direct, direct.IsStatic ? null : fallbackTarget, 0);

			throw NoOverloadError(methods, args, takeSelfFromUserData);
		}

		private static LuaRuntimeException NoOverloadError(MethodInfo[] methods, LuaValue[] args, bool takeSelfFromUserData)
		{
			var signatures = string.Join(", ", methods.Select(method =>
				$"{method.Name}({string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name))})"));
			var hint = takeSelfFromUserData && args.Length > 0 && args[0].TryGetUserData(out _)
				? "\nNote: a userdata first argument is taken as the receiver only when the method can run on its " +
				  "target; call obj:method(...) to pass the receiver explicitly."
				: string.Empty;

			return new LuaRuntimeException(
				$"No matching overload for '{methods[0].Name}' with {args.Length} argument(s).\n" +
				$"Available: {signatures}{hint}");
		}

		/// <summary>
		/// Resolves the receiver of a single-method call: a metatable dispatcher takes it from the first Lua argument
		/// when that argument is a userdata that fits the method and the remaining arguments fit the call; a plain
		/// callback always uses the target it was created with.
		/// </summary>
		/// <remarks>
		/// A userdata first argument that fits as a receiver but leaves a call the method cannot accept is handled like
		/// the overload dispatcher handles it: the same arguments are tried as ordinary arguments with the fallback
		/// target, so <c>obj.method(otherUserdata, x)</c> passes the userdata as the first parameter.
		/// </remarks>
		/// <exception cref="LuaRuntimeException">Neither shape matches the method.</exception>
		private static (object? Target, int ArgOffset) ResolveTarget(
			object? fallback, MethodInfo method, LuaValue[] args, bool takeSelfFromUserData)
		{
			if (!takeSelfFromUserData)
				return (method.IsStatic ? null : fallback, 0);

			if (args.Length > 0 && args[0].TryGetUserData(out var ud) && CanReceive(method, ud.Target))
			{
				if (Fits(method, args.Skip(1).ToArray()))
					return (ud.Target, 1);

				if (Fits(method, args))
					return (method.IsStatic ? null : fallback, 0);

				throw NoOverloadError([method], args, takeSelfFromUserData: true);
			}

			return (method.IsStatic ? null : fallback, 0);
		}

		/// <summary>
		/// Determines whether the Lua arguments can be handed to the method at all.
		/// </summary>
		private static bool Fits(MethodInfo method, LuaValue[] args) =>
			UserDataOverloadResolver.ResolveOverload([method], args, out _) is not null;

		/// <summary>
		/// Determines whether a userdata target can be the receiver of the method: the method must be an instance
		/// method and its declaring type must be assignable from the target.
		/// </summary>
		/// <param name="method">The candidate method.</param>
		/// <param name="target">The CLR object wrapped in the userdata.</param>
		private static bool CanReceive(MethodInfo method, object target)
		{
			if (method.IsStatic)
				return false;

			var declaring = method.DeclaringType;
			return declaring is null || declaring.IsInstanceOfType(target);
		}

		private static bool IsAsyncMethod(MethodInfo method) => AsyncResultTypes.IsAsync(method.ReturnType);
	}
}
