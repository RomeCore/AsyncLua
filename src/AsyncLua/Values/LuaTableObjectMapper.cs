using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace AsyncLua.Values
{
	/// <summary>
	/// Maps a Lua table onto a CLR object - a class, a record or a struct - matching table keys to members by their
	/// normalised names (so <c>surface</c>, <c>surface_title</c> and <c>SurfaceTitle</c> all land on
	/// <c>SurfaceTitle</c>).
	/// </summary>
	/// <remarks>
	/// A type with a parameterless constructor (or a struct) is created first and its remaining keys are assigned to
	/// the public writable properties and fields. A type without one (a positional record, for example) is built
	/// through the public constructor whose parameters all match table keys or have defaults; the keys the constructor
	/// did not take are assigned to members afterwards. An unknown key or a non-string key is an error rather than a
	/// silent drop - a typo in an options table would otherwise go unnoticed.
	/// </remarks>
	public static class LuaTableObjectMapper
	{
		private static readonly ConcurrentDictionary<Type, ObjectShape> _shapes = new();

		/// <summary>
		/// Determines whether a Lua table can be mapped onto <paramref name="type"/>.
		/// </summary>
		/// <param name="type">The target CLR type, with any <see cref="Nullable{T}"/> already unwrapped.</param>
		public static bool CanMap(Type type)
		{
			if (type == typeof(string) || typeof(Delegate).IsAssignableFrom(type))
				return false;

			if (type.IsAbstract || type.IsInterface || type.IsEnum || type.IsPrimitive)
				return false;

			if (type == typeof(decimal) || type == typeof(DateTime) || type == typeof(DateTimeOffset)
				|| type == typeof(TimeSpan) || type == typeof(Guid))
				return false;

			// Dictionaries and collections are converted by the converter itself, before the mapper is asked.
			if (typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
				return false;

			if (!type.IsValueType && type.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Length == 0)
				return false;

			return true;
		}

		/// <summary>
		/// Tries to map <paramref name="table"/> onto <paramref name="type"/>.
		/// </summary>
		/// <param name="table">The table to read.</param>
		/// <param name="type">The target CLR type, with any <see cref="Nullable{T}"/> already unwrapped.</param>
		/// <param name="context">The calling context used for nested conversions.</param>
		/// <param name="result">The created object when the type is mappable.</param>
		/// <returns><see langword="true"/> when the type is mappable and the object was created.</returns>
		/// <exception cref="LuaRuntimeException">A key is not a string, is given twice, is unknown, or a constructor argument is missing.</exception>
		public static bool TryMap(LuaTable table, Type type, LuaCallingContext? context, out object? result)
		{
			result = null;
			if (!CanMap(type))
				return false;

			var shape = _shapes.GetOrAdd(type, CreateShape);
			var entries = new Dictionary<string, LuaValue>(StringComparer.Ordinal);
			foreach (var entry in table.Entries)
			{
				if (!entry.Key.TryGetString(out var key))
					throw new LuaRuntimeException(
						$"Cannot convert a Lua table to '{type.Name}': key '{entry.Key}' is not a string.");

				var normalised = UserDataMetatableGenerator.NormalizeName(key);
				if (entries.ContainsKey(normalised))
					throw new LuaRuntimeException(
						$"Cannot convert a Lua table to '{type.Name}': key '{key}' is given twice.");

				entries.Add(normalised, entry.Value);
			}

			object instance;
			if (shape.DefaultConstructor is not null || type.IsValueType)
			{
				instance = type.IsValueType
					? Activator.CreateInstance(type)!
					: shape.DefaultConstructor!.Invoke(null);
			}
			else
			{
				var constructor = ChooseConstructor(shape, entries, type);
				var parameters = constructor.GetParameters();
				var arguments = new object?[parameters.Length];
				for (int i = 0; i < parameters.Length; i++)
				{
					var normalised = UserDataMetatableGenerator.NormalizeName(parameters[i].Name ?? string.Empty);
					if (entries.TryGetValue(normalised, out var value))
					{
						arguments[i] = LuaValueConverter.ToClrObject(value, parameters[i].ParameterType, context);
						entries.Remove(normalised);
					}
					else
					{
						arguments[i] = parameters[i].DefaultValue;
					}
				}

				instance = constructor.Invoke(arguments);
			}

			foreach (var pair in entries)
			{
				if (!shape.Members.TryGetValue(pair.Key, out var member))
					throw new LuaRuntimeException(
						$"Cannot convert a Lua table to '{type.Name}': unknown member '{pair.Key}'.");

				member.Set(instance, LuaValueConverter.ToClrObject(pair.Value, member.MemberType, context));
			}

			result = instance;
			return true;
		}

		private static ConstructorInfo ChooseConstructor(ObjectShape shape, Dictionary<string, LuaValue> entries, Type type)
		{
			ConstructorInfo? best = null;
			int bestMatches = -1;

			foreach (var constructor in shape.Constructors)
			{
				var matches = 0;
				var fits = true;
				foreach (var parameter in constructor.GetParameters())
				{
					var normalised = UserDataMetatableGenerator.NormalizeName(parameter.Name ?? string.Empty);
					if (entries.ContainsKey(normalised))
					{
						matches++;
						continue;
					}

					if (parameter.HasDefaultValue)
						continue;

					fits = false;
					break;
				}

				if (!fits || matches <= bestMatches)
					continue;

				bestMatches = matches;
				best = constructor;
			}

			return best ?? throw new LuaRuntimeException(
				$"Cannot convert a Lua table to '{type.Name}': no constructor matches the given keys.");
		}

		private static ObjectShape CreateShape(Type type)
		{
			var members = new Dictionary<string, MemberAccessor>(StringComparer.Ordinal);

			const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;

			foreach (var property in type.GetProperties(flags))
			{
				if (property.GetIndexParameters().Length != 0 || property.SetMethod is not { IsPublic: true })
					continue;

				if (property.GetCustomAttribute<LuaHiddenAttribute>() is not null)
					continue;

				members[UserDataMetatableGenerator.NormalizeName(property.Name)] = new MemberAccessor
				{
					MemberType = property.PropertyType,
					Property = property
				};
			}

			foreach (var field in type.GetFields(flags))
			{
				if (field.IsInitOnly || field.IsLiteral || field.GetCustomAttribute<LuaHiddenAttribute>() is not null)
					continue;

				members[UserDataMetatableGenerator.NormalizeName(field.Name)] = new MemberAccessor
				{
					MemberType = field.FieldType,
					Field = field
				};
			}

			var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
			return new ObjectShape
			{
				Members = members,
				DefaultConstructor = constructors.FirstOrDefault(c => c.GetParameters().Length == 0),
				Constructors = constructors
			};
		}

		private sealed class ObjectShape
		{
			public Dictionary<string, MemberAccessor> Members { get; set; } = [];
			public ConstructorInfo? DefaultConstructor { get; set; }
			public ConstructorInfo[] Constructors { get; set; } = [];
		}

		private sealed class MemberAccessor
		{
			public Type MemberType { get; set; } = typeof(object);
			public PropertyInfo? Property { get; set; }
			public FieldInfo? Field { get; set; }

			public void Set(object instance, object? value)
			{
				if (Property is not null)
					Property.SetValue(instance, value);
				else
					Field!.SetValue(instance, value);
			}
		}
	}
}
