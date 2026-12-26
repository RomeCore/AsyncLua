using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace AsyncLua.Values
{
	/// <summary>
	/// Generates Lua metatables for CLR types dynamically via reflection, enabling
	/// seamless interop between Lua and .NET objects wrapped in <see cref="LuaUserData"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The generator creates a <see cref="LuaMetatable"/> that exposes public members
	/// (properties, fields, methods, events) of a .NET type to Lua. The metatable is
	/// cached per <see cref="Type"/> so that reflection is performed only once.
	/// </para>
	/// <para>
	/// Supported member kinds for <c>__index</c>:
	/// <list type="bullet">
	///   <item><description>Properties (read/write respect <c>__newindex</c>)</description></item>
	///   <item><description>Fields</description></item>
	///   <item><description>Methods (with overload resolution, <c>params</c>, <c>ref</c>/<c>out</c>)</description></item>
	///   <item><description>Events (returned as a callable that registers/unregisters handlers)</description></item>
	/// </list>
	/// </para>
	/// <para>
	/// Additional metamethods are generated automatically when the CLR type supports them:
	/// <c>__call</c> (for delegates / <c>Func&lt;&gt;</c> / <c>Action&lt;&gt;</c>),
	/// <c>__tostring</c>, <c>__len</c> (for <c>Count</c> / <c>Length</c> properties),
	/// <c>__pairs</c> (for <see cref="IEnumerable"/>), <c>__name</c>.
	/// </para>
	/// <para>
	/// A type can also declare metamethods explicitly: a method marked with <see cref="LuaMetamethodAttribute"/>
	/// becomes the metamethod event it names, and a static C# operator becomes the matching Lua event
	/// (<c>operator ==</c> -> <c>__eq</c>, <c>operator +</c> -> <c>__add</c>, ...). An explicit attribute wins over
	/// an operator, and both win over the convention-based metamethods listed above.
	/// </para>
	/// <para>
	/// Every type also has a second, static metatable carried by a static type object
	/// (<see cref="CreateStaticObject"/>): its <c>__index</c> exposes the static members only, its <c>__call</c>
	/// constructs instances through the public constructors, and <see cref="LuaStaticAttribute"/> chooses whether a
	/// static member is shown on instances too.
	/// </para>
	/// </remarks>
	public static class UserDataMetatableGenerator
	{
		private static readonly ConcurrentDictionary<(Type Type, bool IsStatic), LuaTable> _cache = new();
		private static readonly ConcurrentDictionary<Type, LuaUserData> _staticObjects = new();

		/// <summary>
		/// Maps the C# operator method names the generator resolves to Lua metamethods.
		/// </summary>
		/// <remarks>
		/// The Lua comparison events cover both directions: the interpreter derives <c>~=</c> from <c>__eq</c> and
		/// <c>&gt;</c>/<c>&gt;=</c> from <c>__lt</c>/<c>__le</c> with swapped operands, so <c>op_Inequality</c>,
		/// <c>op_GreaterThan</c> and <c>op_GreaterThanOrEqual</c> have no entry of their own.
		/// </remarks>
		private static readonly Dictionary<string, string> _operatorMetamethods = new(StringComparer.Ordinal)
		{
			["op_Equality"] = "__eq",
			["op_LessThan"] = "__lt",
			["op_LessThanOrEqual"] = "__le",
			["op_Addition"] = "__add",
			["op_Subtraction"] = "__sub",
			["op_Multiply"] = "__mul",
			["op_Division"] = "__div",
			["op_Modulus"] = "__mod",
			["op_UnaryNegation"] = "__unm",
			["op_BitwiseAnd"] = "__band",
			["op_BitwiseOr"] = "__bor",
			["op_ExclusiveOr"] = "__bxor",
			["op_OnesComplement"] = "__bnot",
			["op_LeftShift"] = "__shl",
			["op_RightShift"] = "__shr",
		};

		// ── Public API ────────────────────────────────────────────────────

		/// <summary>
		/// Gets or creates a cached metatable for the specified CLR type.
		/// </summary>
		/// <param name="type">The CLR type to generate a metatable for.</param>
		/// <param name="isStatic">
		/// <see langword="true"/> for the static metatable carried by a static type object (static members and
		/// constructors); <see langword="false"/> for an instance userdata metatable.
		/// </param>
		/// <returns>A <see cref="LuaMetatable"/> that exposes the type's public members.</returns>
		public static LuaTable GetOrCreate(Type type, bool isStatic = false) =>
			_cache.GetOrAdd((type, isStatic), key => CreateMetatable(key.Type, key.IsStatic));

		/// <summary>
		/// Gets or creates a cached metatable for the userdata: the static metatable when the userdata wraps a
		/// <see cref="Type"/> (a static type object), the instance metatable otherwise.
		/// </summary>
		/// <param name="userData">The userdata whose CLR type is used for lookup.</param>
		/// <returns>A <see cref="LuaMetatable"/> that exposes the type's public members.</returns>
		public static LuaTable GetOrCreate(LuaUserData userData) =>
			userData.Target is Type type
				? GetOrCreate(type, isStatic: true)
				: GetOrCreate(userData.Target.GetType());

		/// <summary>
		/// Creates a metatable for the specified CLR type (always creates a new one; does not cache).
		/// </summary>
		/// <param name="type">The CLR type to generate a metatable for.</param>
		/// <param name="isStatic">
		/// <see langword="true"/> for the static metatable carried by a static type object; <see langword="false"/>
		/// for an instance userdata metatable.
		/// </param>
		/// <returns>A <see cref="LuaMetatable"/> that exposes the type's public members.</returns>
		/// <exception cref="InvalidOperationException"><see cref="LuaStaticAttribute"/> is put on an instance member.</exception>
		public static LuaTable CreateMetatable(Type type, bool isStatic = false)
		{
			ValidateStaticAttributes(type);

			return isStatic ? CreateStaticMetatable(type) : CreateInstanceMetatable(type);
		}

		/// <summary>
		/// Gets the userdata that stands for the CLR type itself: its metatable exposes the static members and the
		/// public constructors of the type, through <c>__index</c> and <c>__call</c> respectively.
		/// </summary>
		/// <param name="type">The CLR type the object stands for.</param>
		/// <returns>The cached static object of the type.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="type"/> is <see langword="null"/>.</exception>
		public static LuaUserData CreateStaticObject(Type type)
		{
			if (type is null)
				throw new ArgumentNullException(nameof(type));

			return _staticObjects.GetOrAdd(type, static t =>
			{
				var userData = new LuaUserData(t, t.Name);
				userData.Metatable = GetOrCreate(t, isStatic: true);
				return userData;
			});
		}

		private static LuaTable CreateInstanceMetatable(Type type)
		{
			var mt = new LuaTable();

			// Explicit [LuaMetamethod] members and static operators come first, so the conventions below fill in
			// only what is left: the attribute beats the operator, the operator beats the convention.
			CollectMetamethods(type, mt);

			// Structural events belong to the generator and cannot be overridden.
			mt.Set(LuaMetatableEvent.Name, new LuaValue(type.FullName ?? type.Name));
			mt.Set(LuaMetatableEvent.Index, CreateIndexFunction(type, isStatic: false));
			mt.Set(LuaMetatableEvent.NewIndex, CreateNewIndexFunction(type, isStatic: false));
			mt.Set(LuaMetatableEvent.MetaTable, new LuaValue("This userdata metatable is protected."));

			if (!mt.ContainsKey(LuaMetatableEvent.ToString))
				mt.Set(LuaMetatableEvent.ToString, CreateToStringFunction(type));

			if (!mt.ContainsKey(LuaMetatableEvent.Call) && FindCallMethod(type) is { } callMethod)
				mt.Set(LuaMetatableEvent.Call, LuaCallbackGenerator.CreateMemberDispatcher(null, callMethod));

			if (!mt.ContainsKey(LuaMetatableEvent.Len) && CreateLenFunction(type) is { } lenFunc)
				mt.Set(LuaMetatableEvent.Len, lenFunc);

			if (!mt.ContainsKey(LuaMetatableEvent.Pairs)
				&& typeof(IEnumerable).IsAssignableFrom(type) && type != typeof(string))
				mt.Set(LuaMetatableEvent.Pairs, CreatePairsFunction());

			return mt;
		}

		/// <summary>
		/// Creates the metatable of a static type object: static members through <c>__index</c>/<c>__newindex</c> and
		/// constructors through <c>__call</c>. No metamethods or operators are attached - they describe instances.
		/// </summary>
		private static LuaTable CreateStaticMetatable(Type type)
		{
			var mt = new LuaTable();

			mt.Set(LuaMetatableEvent.Name, new LuaValue(type.FullName ?? type.Name));
			mt.Set(LuaMetatableEvent.Index, CreateIndexFunction(type, isStatic: true));
			mt.Set(LuaMetatableEvent.NewIndex, CreateNewIndexFunction(type, isStatic: true));
			mt.Set(LuaMetatableEvent.MetaTable, new LuaValue("This userdata metatable is protected."));
			mt.Set(LuaMetatableEvent.ToString, CreateStaticToStringFunction(type));
			mt.Set(LuaMetatableEvent.Call, CreateConstructorFunction(type));

			return mt;
		}

		/// <summary>
		/// Creates the <c>__tostring</c> of a static type object: <c>type:Namespace.Name</c>.
		/// </summary>
		private static LuaValue CreateStaticToStringFunction(Type type)
		{
			var text = $"type:{type.FullName ?? type.Name}";
			return new LuaCallbackFunction((_, _) => [new LuaValue(text)], "__tostring");
		}

		/// <summary>
		/// Creates the <c>__call</c> of a static type object: it constructs an instance through one of the public
		/// constructors, or reports that the type cannot be constructed when it has none.
		/// </summary>
		private static LuaValue CreateConstructorFunction(Type type)
		{
			var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
			if (constructors.Length == 0)
			{
				LuaCallbackFunction.CallbackDelegate refuse = (_, _) =>
					throw new LuaRuntimeException($"'{type.Name}' has no public constructor.");
				return new LuaCallbackFunction(refuse, "__call");
			}

			var construct = LuaCallbackGenerator.CreateConstructor(constructors);

			// A __call metamethod receives the object itself first; the constructor takes the arguments after it.
			return new LuaCallbackFunction((ctx, args) =>
				construct.Invoke(ctx, args.Length > 0 ? args.Skip(1).ToArray() : args), "__call");
		}

		/// <summary>
		/// Wraps a CLR object in a <see cref="LuaUserData"/> with an auto-generated metatable
		/// and attaches it to the specified global name in the Lua state.
		/// </summary>
		/// <param name="state">The Lua state to register into.</param>
		/// <param name="name">The global name under which to expose the object.</param>
		/// <param name="target">The CLR object to wrap.</param>
		/// <param name="type">Optional: the CLR type to use for metatable generation. If <see langword="null"/>, uses <c>target.GetType()</c>.</param>
		/// <returns>The created <see cref="LuaUserData"/> instance.</returns>
		public static LuaUserData RegisterObject(LuaState state, string name, object target, Type? type = null)
		{
			if (type is null && target is Type staticType)
				return RegisterStaticObject(state, name, staticType);

			var ud = new LuaUserData(target, target.GetType().Name);
			ud.Metatable = GetOrCreate(type ?? target.GetType());
			state.SetGlobal(name, ud);
			return ud;
		}

		/// <summary>
		/// Wraps a CLR object in a <see cref="LuaUserData"/> with an auto-generated metatable
		/// and adds it to the specified parent table.
		/// </summary>
		/// <param name="table">The Lua table to add the object to.</param>
		/// <param name="key">The key under which to store the object.</param>
		/// <param name="target">The CLR object to wrap.</param>
		/// <param name="type">Optional: the CLR type to use for metatable generation. If <see langword="null"/>, uses <c>target.GetType()</c>.</param>
		/// <returns>The created <see cref="LuaUserData"/> instance.</returns>
		public static LuaUserData RegisterObject(LuaTable table, LuaValue key, object target, Type? type = null)
		{
			if (type is null && target is Type staticType)
				return RegisterStaticObject(table, key, staticType);

			var ud = new LuaUserData(target, target.GetType().Name);
			ud.Metatable = GetOrCreate(type ?? target.GetType());
			table.Set(key, ud);
			return ud;
		}

		/// <summary>
		/// Attaches the static object of a type (<see cref="CreateStaticObject"/>) to the specified global name in the
		/// Lua state.
		/// </summary>
		/// <param name="state">The Lua state to register into.</param>
		/// <param name="name">The global name under which to expose the type.</param>
		/// <param name="type">The CLR type the object stands for.</param>
		/// <returns>The static object.</returns>
		public static LuaUserData RegisterStaticObject(LuaState state, string name, Type type)
		{
			var userData = CreateStaticObject(type);
			state.SetGlobal(name, (LuaValue)userData);
			return userData;
		}

		/// <summary>
		/// Attaches the static object of a type (<see cref="CreateStaticObject"/>) to the specified parent table.
		/// </summary>
		/// <param name="table">The Lua table to add the type object to.</param>
		/// <param name="key">The key under which to store the type object.</param>
		/// <param name="type">The CLR type the object stands for.</param>
		/// <returns>The static object.</returns>
		public static LuaUserData RegisterStaticObject(LuaTable table, LuaValue key, Type type)
		{
			var userData = CreateStaticObject(type);
			table.Set(key, (LuaValue)userData);
			return userData;
		}

		/// <summary>
		/// Clears the cached metatables and static type objects, forcing regeneration on next access.
		/// </summary>
		public static void ClearCache()
		{
			_cache.Clear();
			_staticObjects.Clear();
		}

		// ── Explicit metamethods ─────────────────────────────────────────

		/// <summary>
		/// Collects the metamethods the type declares explicitly: methods marked with
		/// <see cref="LuaMetamethodAttribute"/> first, then the static operators the generator knows.
		/// </summary>
		/// <param name="type">The CLR type to inspect.</param>
		/// <param name="mt">The metatable being built; an event already present is left alone.</param>
		private static void CollectMetamethods(Type type, LuaTable mt)
		{
			const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic
				| BindingFlags.Instance | BindingFlags.Static;

			foreach (var method in type.GetMethods(declared))
			{
				if (method.GetCustomAttribute<LuaMetamethodAttribute>() is not { } attribute)
					continue;

				SetMetamethod(mt, attribute.EventName, method);
			}

			var operators = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
			foreach (var method in operators)
			{
				if (!method.IsSpecialName || !_operatorMetamethods.TryGetValue(method.Name, out var eventName))
					continue;

				SetMetamethod(mt, eventName, method);
			}
		}

		/// <summary>
		/// Stores one metamethod under its event key unless an earlier source already defined that event.
		/// </summary>
		/// <param name="mt">The metatable being built.</param>
		/// <param name="eventName">The Lua metamethod name, e.g. <c>__eq</c>.</param>
		/// <param name="method">The CLR method implementing it.</param>
		private static void SetMetamethod(LuaTable mt, string eventName, MethodInfo method)
		{
			var key = new LuaValue(eventName);
			if (mt.ContainsKey(key))
				return;

			mt.Set(key, CreateMetamethodFunction(method));
		}

		/// <summary>
		/// Builds the Lua callback that invokes a CLR method as a metamethod.
		/// </summary>
		/// <param name="method">The method implementing the metamethod.</param>
		/// <returns>The metamethod as a Lua function.</returns>
		/// <remarks>
		/// An instance method takes its target from the first Lua argument (<c>self</c>), which is not passed to the
		/// method; a static method (an operator, for example) receives every Lua argument as a plain parameter.
		/// </remarks>
		private static LuaCallbackFunction CreateMetamethodFunction(MethodInfo method)
		{
			var parameters = method.GetParameters();
			var returnType = method.ReturnType;
			var isAsync = AsyncResultTypes.IsAsync(returnType);
			var returnsVoid = AsyncResultTypes.ReturnsNoValue(returnType);
			int argOffset = method.IsStatic ? 0 : 1;

			if (isAsync)
			{
				return new LuaCallbackFunction(async (ctx, args) =>
				{
					try
					{
						var target = ResolveMetamethodTarget(method, args);
						var callArgs = UserDataOverloadResolver.PrepareCallArguments(ctx, method, parameters, args, argOffset);
						var result = method.Invoke(target, callArgs);
						if (AsyncResultTypes.AsTask(result) is { } task)
						{
							await task.ConfigureAwait(false);
							LuaValue[] results = returnsVoid ? [] : LuaCallbackGenerator.ConvertMethodResult(AsyncResultTypes.GetResult(task));
							return LuaCallbackGenerator.AppendByRefResults(method, callArgs, results);
						}

						LuaValue[] immediate = returnsVoid ? [] : LuaCallbackGenerator.ConvertMethodResult(result);
						return LuaCallbackGenerator.AppendByRefResults(method, callArgs, immediate);
					}
					catch (TargetInvocationException tie)
					{
						throw new LuaRuntimeException($"Metamethod error: {tie.InnerException?.Message ?? tie.Message}");
					}
					catch (Exception ex)
					{
						throw new LuaRuntimeException($"Metamethod error: {ex.Message}");
					}
				}, method.Name, isAsync: true);
			}

			return new LuaCallbackFunction((ctx, args) =>
			{
				try
				{
					var target = ResolveMetamethodTarget(method, args);
					var callArgs = UserDataOverloadResolver.PrepareCallArguments(ctx, method, parameters, args, argOffset);
					var result = method.Invoke(target, callArgs);
					LuaValue[] results = returnsVoid ? [] : LuaCallbackGenerator.ConvertMethodResult(result);
					return LuaCallbackGenerator.AppendByRefResults(method, callArgs, results);
				}
				catch (TargetInvocationException tie)
				{
					throw new LuaRuntimeException($"Metamethod error: {tie.InnerException?.Message ?? tie.Message}");
				}
				catch (Exception ex)
				{
					throw new LuaRuntimeException($"Metamethod error: {ex.Message}");
				}
			}, method.Name, isAsync: false);
		}

		/// <summary>
		/// Gets the CLR object an instance metamethod runs against: the target of the first Lua argument.
		/// </summary>
		/// <param name="method">The metamethod being invoked.</param>
		/// <param name="args">The Lua arguments of the metamethod call.</param>
		/// <returns><see langword="null"/> for a static method, the userdata target for an instance method.</returns>
		private static object? ResolveMetamethodTarget(MethodInfo method, LuaValue[] args)
		{
			if (method.IsStatic)
				return null;

			if (args.Length == 0 || !args[0].TryGetUserData(out var ud))
				throw new LuaRuntimeException($"Metamethod '{method.Name}' requires a userdata operand.");

			return ud.Target;
		}

		// ── __tostring ────────────────────────────────────────────────────

		private static LuaValue CreateToStringFunction(Type type)
		{
			return new LuaCallbackFunction(
				(ctx, args) =>
				{
					if (args.Length == 0 || !args[0].TryGetUserData(out var ud))
						return [new LuaValue(type.FullName ?? type.Name)];
					return [new LuaValue(ud.Target.ToString() ?? "")];
				},
				"__tostring");
		}

		// ── Member name mapping ─────────────────────────────────────────────

		/// <summary>
		/// Normalises a member name for fuzzy matching: strips <c>'_'</c> and <c>'-'</c>
		/// and converts to lowercase. This enables callers to use snake_case, kebab-case,
		/// PascalCase, camelCase, or any mix thereof — they all map to the same normalised key.
		/// </summary>
		/// <example>
		/// <c>"Rotate180"</c>, <c>"rotate_180"</c>, <c>"ROTATE_180"</c> all normalise to <c>"rotate180"</c>.
		/// </example>
		public static string NormalizeName(string name)
		{
			var sb = new System.Text.StringBuilder(name.Length);
			foreach (char c in name)
			{
				if (c != '_' && c != '-')
					sb.Append(char.ToLowerInvariant(c));
			}
			return sb.ToString();
		}

		/// <summary>
		/// Builds a case-insensitive member lookup dictionary keyed by normalised names
		/// (lowercased, with <c>'_'</c> and <c>'-'</c> stripped). Filters members by
		/// <see cref="LuaHiddenAttribute"/>, <see cref="LuaVisibleAttribute"/> and the surface they belong to
		/// (<see cref="LuaStaticAttribute"/>).
		/// </summary>
		/// <param name="type">The CLR type to inspect.</param>
		/// <param name="includeNonPublic">Whether non-public members are looked up (the rest of the visibility rules still apply).</param>
		/// <param name="isStatic">
		/// <see langword="true"/> for the static type object surface (static members only); <see langword="false"/> for
		/// the instance surface (instance members plus the static ones whose surface is not static-only).
		/// </param>
		private static Dictionary<string, MemberInfo[]> BuildMemberLookup(Type type, bool includeNonPublic = false, bool isStatic = false)
		{
			var flags = BindingFlags.Public | BindingFlags.Static;
			if (!isStatic)
				flags |= BindingFlags.Instance;
			if (includeNonPublic)
				flags |= BindingFlags.NonPublic;

			var members = type.GetMembers(flags)
				.Where(member => IsOnSurface(member, isStatic) && IsMemberVisible(member))
				.ToArray();

			var lookup = new Dictionary<string, MemberInfo[]>(StringComparer.Ordinal);

			foreach (var member in members)
			{
				var normalised = NormalizeName(member.Name);

				if (lookup.TryGetValue(normalised, out var existing))
				{
					var newArr = new MemberInfo[existing.Length + 1];
					Array.Copy(existing, newArr, existing.Length);
					newArr[existing.Length] = member;
					lookup[normalised] = newArr;
				}
				else
				{
					lookup[normalised] = new[] { member };
				}
			}

			return lookup;
		}

		/// <summary>
		/// Determines whether the member belongs to the surface being built: a static metatable takes static members
		/// only, an instance metatable hides the static members marked <see cref="LuaStaticSurface.Static"/>.
		/// </summary>
		/// <param name="member">The member to check.</param>
		/// <param name="isStatic">Whether the static type object surface is being built.</param>
		private static bool IsOnSurface(MemberInfo member, bool isStatic)
		{
			var memberIsStatic = IsStaticMember(member);
			if (isStatic)
				return memberIsStatic;

			if (!memberIsStatic)
				return true;

			return member.GetCustomAttribute<LuaStaticAttribute>()?.Surface != LuaStaticSurface.Static;
		}

		/// <summary>
		/// Determines whether the member is a static one (a static method, property, field or event).
		/// </summary>
		/// <param name="member">The member to check.</param>
		private static bool IsStaticMember(MemberInfo member) => member switch
		{
			MethodBase method => method.IsStatic,
			PropertyInfo property => (property.GetMethod ?? property.SetMethod)?.IsStatic == true,
			FieldInfo field => field.IsStatic,
			EventInfo evt => (evt.AddMethod ?? evt.RemoveMethod)?.IsStatic == true,
			_ => false,
		};

		/// <summary>
		/// Throws when <see cref="LuaStaticAttribute"/> is put on a member that is not static: the attribute chooses
		/// between the static and the instance surface, so on an instance member it has no meaning.
		/// </summary>
		/// <param name="type">The CLR type whose members are validated.</param>
		private static void ValidateStaticAttributes(Type type)
		{
			const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic
				| BindingFlags.Instance | BindingFlags.Static;

			foreach (var member in type.GetMembers(all))
			{
				if (member.GetCustomAttribute<LuaStaticAttribute>() is null || IsStaticMember(member))
					continue;

				throw new InvalidOperationException(
					$"'{type.Name}.{member.Name}': [LuaStatic] applies to static members only.");
			}
		}

		/// <summary>
		/// Determines whether a member is visible to Lua.
		/// A member is visible if:
		/// - It does NOT have <see cref="LuaHiddenAttribute"/>, AND
		/// - It either is public OR has <see cref="LuaVisibleAttribute"/>.
		/// </summary>
		private static bool IsMemberVisible(MemberInfo member)
		{
			if (member.GetCustomAttribute<LuaHiddenAttribute>() != null)
				return false;

			// A metamethod is a metatable entry, not an ordinary member: the attribute keeps it out of __index.
			if (member is MethodInfo metamethod && metamethod.GetCustomAttribute<LuaMetamethodAttribute>() != null)
				return false;

			if (member is PropertyInfo prop)
			{
				// Properties: consider the getter/setter accessibility.
				var getMethod = prop.GetMethod;
				var setMethod = prop.SetMethod;
				bool hasPublicAccessor = (getMethod != null && getMethod.IsPublic)
				                      || (setMethod != null && setMethod.IsPublic);
				if (hasPublicAccessor)
					return true;
			}

			// For methods, fields, events — check public or [LuaVisible].
			if (member is MethodBase mb && mb.IsPublic)
				return true;
			if (member is FieldInfo fi && fi.IsPublic)
				return true;
			if (member is EventInfo ei && ei.AddMethod != null && ei.AddMethod.IsPublic)
				return true;

			// Non-public with [LuaVisible].
			if (member.GetCustomAttribute<LuaVisibleAttribute>() != null)
				return true;

			return false;
		}

		// ── __index ──────────────────────────────────────────────────────

		private static LuaValue CreateIndexFunction(Type type, bool isStatic)
		{
			var lookup = BuildMemberLookup(type, includeNonPublic: true, isStatic);

			return new LuaCallbackFunction(
				(ctx, args) =>
				{
					if (args.Length < 2 || !args[0].TryGetUserData(out var ud))
						return [];

					var key = args[1];
					if (!key.TryGetString(out var keyStr))
						return [];

					var luaName = keyStr;
					if (!lookup.TryGetValue(NormalizeName(luaName), out var memberGroup))
						return [];

					var target = ud.Target;

					// Properties (read).
					foreach (var member in memberGroup)
					{
						if (member is PropertyInfo prop && prop.CanRead)
						{
							try
							{
								var propValue = prop.GetValue(prop.GetMethod!.IsStatic ? null : target);
								var converted = LuaValueConverter.ToLuaValue(propValue);
								return [converted];
							}
							catch (Exception ex)
							{
								throw new LuaRuntimeException($"Error reading property '{luaName}': {ex.Message}");
							}
						}
					}

					// Fields.
					foreach (var member in memberGroup)
					{
						if (member is FieldInfo field)
						{
							try
							{
								var fieldValue = field.GetValue(field.IsStatic ? null : target);
								var converted = LuaValueConverter.ToLuaValue(fieldValue);
								return [converted];
							}
							catch (Exception ex)
							{
								throw new LuaRuntimeException($"Error reading field '{luaName}': {ex.Message}");
							}
						}
					}

					// Events.
					foreach (var member in memberGroup)
					{
						if (member is EventInfo evt)
							return [CreateEventAccessor(evt, target)];
					}

					// Methods.
					var methods = memberGroup.OfType<MethodInfo>().ToArray();
					if (methods.Length > 0)
						return [LuaCallbackGenerator.CreateMemberDispatcher(target, methods)];

					return [];
				},
				"__index");
		}

		// ── __newindex ──────────────────────────────────────────────────

		private static LuaValue CreateNewIndexFunction(Type type, bool isStatic)
		{
			var lookup = BuildMemberLookup(type, includeNonPublic: true, isStatic);

			return new LuaCallbackFunction(
				(ctx, args) =>
				{
					if (args.Length < 3 || !args[0].TryGetUserData(out var ud))
						return [];

					var key = args[1];
					if (!key.TryGetString(out var keyStr))
						return [];

					var value = args[2];
					var luaName = keyStr;

					if (!lookup.TryGetValue(NormalizeName(luaName), out var memberGroup))
						return [];

					var target = ud.Target;

					foreach (var member in memberGroup)
					{
						if (member is PropertyInfo prop && prop.CanWrite)
						{
							try
							{
								var converted = LuaValueConverter.ToClrObject(value, prop.PropertyType, ctx);
								prop.SetValue(prop.SetMethod!.IsStatic ? null : target, converted);
								return [];
							}
							catch (Exception ex)
							{
								throw new LuaRuntimeException($"Error setting property '{luaName}': {ex.Message}");
							}
						}

						if (member is FieldInfo field)
						{
							try
							{
								var converted = LuaValueConverter.ToClrObject(value, field.FieldType, ctx);
								field.SetValue(field.IsStatic ? null : target, converted);
								return [];
							}
							catch (Exception ex)
							{
								throw new LuaRuntimeException($"Error setting field '{luaName}': {ex.Message}");
							}
						}
					}

					return [];
				},
				"__newindex");
		}

		// ── __call ───────────────────────────────────────────────────────

		private static MethodInfo? FindCallMethod(Type type)
		{
			if (typeof(Delegate).IsAssignableFrom(type))
				return type.GetMethod("Invoke");

			var invoke = type.GetMethod("Invoke", BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
			if (invoke != null)
				return invoke;

			return null;
		}

		// ── Event accessor ───────────────────────────────────────────────

		private static LuaValue CreateEventAccessor(EventInfo evt, object? target)
		{
			return new LuaCallbackFunction((ctx, args) =>
			{
				if (args.Length < 2 || !args[1].TryGetFunction(out var handler))
					throw new LuaRuntimeException("Event handler must be a function.");

				bool add = args.Length < 3 || args[2].ToBoolean();
				var eventType = evt.EventHandlerType;
				Delegate d = LuaDelegateFactory.Create(eventType!, ctx, handler);

				try
				{
					if (add)
						evt.AddMethod!.Invoke(evt.AddMethod.IsStatic ? null : target, new object[] { d });
					else
						evt.RemoveMethod!.Invoke(evt.RemoveMethod.IsStatic ? null : target, new object[] { d });
				}
				catch (Exception ex)
				{
					throw new LuaRuntimeException($"Event error: {ex.Message}");
				}

				return [];
			},
			evt.Name);
		}

		// ── __len ────────────────────────────────────────────────────────

		private static LuaValue? CreateLenFunction(Type type)
		{
			var countProp = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
				.FirstOrDefault(p => (p.Name == "Count" || p.Name == "Length") && p.CanRead && p.PropertyType == typeof(int));

			if (countProp == null)
				return null;

			return new LuaCallbackFunction((ctx, args) =>
			{
				if (args.Length == 0 || !args[0].TryGetUserData(out var ud))
					return [new LuaValue(0)];

				try
				{
					var val = countProp.GetValue(ud.Target);
					return [new LuaValue(val is int i ? i : 0)];
				}
				catch
				{
					return [new LuaValue(0)];
				}
			},
			"__len");
		}

		// ── __pairs ──────────────────────────────────────────────────────

		private static LuaValue CreatePairsFunction()
		{
			return new LuaCallbackFunction((ctx, args) =>
			{
				if (args.Length == 0 || !args[0].TryGetUserData(out var ud))
					return [];

				var enumerable = ud.Target as IEnumerable;
				if (enumerable == null)
					return [];

				var iter = new LuaCallbackFunction(
					(ctx2, args2) =>
					{
						LuaUserData? ud2 = args2[0].TryGetUserData(out var ud2Value) ? ud2Value : null;
						double? prevIdx = args2.Length > 1 && args2[1].TryGetNumber(out var prevValue) ? prevValue : null;

						if (ud2?.Target is not IEnumerable en)
							return [LuaValue.Nil];

						var enumerator = en.GetEnumerator();

						int start = prevIdx != null ? (int)prevIdx.Value : 0;
						for (int i = 0; i < start; i++)
						{
							if (!enumerator.MoveNext())
							{
								TryDispose(enumerator);
								return [LuaValue.Nil];
							}
						}

						if (enumerator.MoveNext())
						{
							var key = new LuaValue(start + 1);
							var val = LuaValueConverter.ToLuaValue(enumerator.Current);
							TryDispose(enumerator);
							return [key, val];
						}

						TryDispose(enumerator);
						return [LuaValue.Nil];
					},
					"pairs_iter");

				return [iter, ud, LuaValue.Nil];
			},
			"__pairs");
		}

		private static void TryDispose(IEnumerator enumerator)
		{
			if (enumerator is IDisposable disposable)
				disposable.Dispose();
		}
	}
}
