using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading.Tasks;

namespace AsyncLua.Values
{
	/// <summary>
	/// Provides bidirectional conversion between CLR objects and <see cref="LuaValue"/> types.
	/// </summary>
	public static class LuaValueConverter
	{
		/// <summary>
		/// Converts a CLR <see cref="object"/> to its nearest <see cref="LuaValue"/> equivalent.
		/// </summary>
		public static LuaValue ToLuaValue(object? value)
		{
			if (value is null)
				return LuaValue.Nil;

			if (value is LuaValue lv)
				return lv;

			if (value is LuaTable tableValue)
				return new LuaValue(tableValue);
			if (value is LuaFunction functionValue)
				return new LuaValue(functionValue);
			if (value is LuaUserData userDataValue)
				return new LuaValue(userDataValue);
			if (value is LuaThread threadValue)
				return new LuaValue(threadValue);

			var type = value.GetType();

			if (value is bool b)
				return LuaValue.FromBoolean(b);
			if (value is sbyte sb)
				return new LuaValue(sb);
			if (value is byte ub)
				return new LuaValue(ub);
			if (value is short s)
				return new LuaValue(s);
			if (value is ushort us)
				return new LuaValue(us);
			if (value is int i)
				return new LuaValue(i);
			if (value is uint ui)
				return new LuaValue(ui);
			if (value is long l)
				return new LuaValue(l);
			if (value is ulong ul)
				return new LuaValue(ul);
			if (value is float f)
				return new LuaValue(f);
			if (value is double d)
				return new LuaValue(d);
			if (value is decimal m)
				return new LuaValue((double)m);
			if (value is char c)
				return new LuaValue(c.ToString());
			if (value is string str)
				return LuaValue.FromString(str);
			if (value is Enum)
				return new LuaValue(value.ToString() ?? string.Empty);

			if (value is Task task)
				return WrapTask(task);

			// ValueTask is not referenced on netstandard2.0, so it is reached by reflection and awaited as its Task.
			if (AsyncResultTypes.IsValueTask(type) && AsyncResultTypes.AsTask(value) is { } valueTask)
				return WrapTask(valueTask);

			// A delegate becomes a real Lua function.
			if (value is Delegate delegation)
				return LuaCallbackGenerator.Create(delegation);

			if (type.IsArray)
			{
				var arr = (Array)value;
				var table = new LuaTable(arr.Length);
				for (int idx = 0; idx < arr.Length; idx++)
					table.Set(idx + 1, ToLuaValue(arr.GetValue(idx)));
				return table;
			}

			if (value is IDictionary dict)
			{
				var table = new LuaTable(dict.Count);
				foreach (DictionaryEntry entry in dict)
					table.Set(ToLuaValue(entry.Key), ToLuaValue(entry.Value));
				return table;
			}

			if (value is IEnumerable enumerable && type != typeof(string))
			{
				var table = new LuaTable();
				int idx = 1;
				foreach (var item in enumerable)
					table.Set(idx++, ToLuaValue(item));
				return table;
			}

			// A Type becomes the static object of the type: static members and constructors, not System.Type reflection.
			if (value is Type staticType)
				return UserDataMetatableGenerator.CreateStaticObject(staticType);

			var ud = new LuaUserData(value, type.Name);
			ud.Metatable = UserDataMetatableGenerator.GetOrCreate(ud);
			return ud;
		}

		/// <summary>
		/// Converts a <see cref="LuaValue"/> back to a CLR <typeparamref name="T"/>.
		/// </summary>
		public static T? ToClrObject<T>(this LuaValue value)
		{
			if (ToClrObject(value, typeof(T)) is T result)
				return result;
			return default;
		}

		/// <summary>
		/// Converts a <see cref="LuaValue"/> back to a CLR <see cref="object"/> of the specified target type.
		/// </summary>
		/// <param name="value">The Lua value to convert.</param>
		/// <param name="targetType">The CLR type to convert to.</param>
		/// <param name="context">
		/// The calling context of the conversion; a Lua function passed where a delegate is expected needs it to run
		/// when the delegate is invoked. <see langword="null"/> everywhere a delegate cannot appear.
		/// </param>
		public static object? ToClrObject(this LuaValue value, Type targetType, LuaCallingContext? context = null)
		{
			if (targetType.IsByRef)
				targetType = targetType.GetElementType()!;

			if (targetType == typeof(LuaValue))
				return value;

			// Check if the payload already is of the target type.
			if (targetType != typeof(object)
				&& value.TryGetObject(out var payload)
				&& targetType.IsInstanceOfType(payload))
				return payload;

			if (value.IsNil)
				return targetType.IsValueType ? Activator.CreateInstance(targetType) : null;

			// Unwrap Nullable<T> to its underlying type for conversion.
			var actualType = Nullable.GetUnderlyingType(targetType) ?? targetType;

			if (value.TryGetBoolean(out var b))
				return Convert.ChangeType(b, actualType, CultureInfo.InvariantCulture);

			if (value.TryGetNumber(out var num))
				return ConvertNumber(num, actualType);

			if (value.TryGetString(out var str))
				return ConvertString(str, actualType);

			if (value.TryGetTable(out var table))
				return ConvertTable(table, targetType, actualType, context);

			if (value.TryGetUserData(out var ud))
				return ud.Target;

			if (value.TryGetFunction(out var function))
			{
				if (typeof(Delegate).IsAssignableFrom(actualType))
					return LuaDelegateFactory.Create(actualType, context, function);

				return function;
			}

			if (value.TryGetObject(out payload))
				return payload;

			if (value.TryGetTask(out var task))
				return task;

			return value;
		}

		/// <summary>
		/// Converts a Lua number to the target type, covering the shapes <see cref="Convert.ChangeType(object, Type, IFormatProvider)"/>
		/// refuses: characters and enums.
		/// </summary>
		private static object? ConvertNumber(double number, Type targetType)
		{
			if (targetType == typeof(char))
			{
				if (double.IsNaN(number) || number < char.MinValue || number > char.MaxValue
					|| Math.Floor(number) != number)
					throw new LuaRuntimeException(
						$"Cannot convert the number {number.ToString(CultureInfo.InvariantCulture)} to a character.");

				return (char)(int)number;
			}

			if (targetType.IsEnum)
			{
				var underlying = Enum.GetUnderlyingType(targetType);
				var underlyingValue = Convert.ChangeType(number, underlying, CultureInfo.InvariantCulture);
				return Enum.ToObject(targetType, underlyingValue!);
			}

			// Invariant culture on purpose: Lua writes decimals with a dot whatever the host locale is.
			return Convert.ChangeType(number, targetType, CultureInfo.InvariantCulture);
		}

		/// <summary>
		/// Converts a Lua string to the target type: enums are parsed by name, a character needs exactly one symbol,
		/// everything else goes through <see cref="Convert.ChangeType(object, Type, IFormatProvider)"/> with the
		/// invariant culture.
		/// </summary>
		private static object? ConvertString(string text, Type targetType)
		{
			if (targetType == typeof(string) || targetType == typeof(object))
				return text;

			if (targetType.IsEnum)
				return Enum.Parse(targetType, text, ignoreCase: true);

			if (targetType == typeof(char))
			{
				if (text.Length != 1)
					throw new LuaRuntimeException(
						$"Cannot convert the string '{text}' to a character: exactly one character is expected.");

				return text[0];
			}

			return Convert.ChangeType(text, targetType, CultureInfo.InvariantCulture);
		}

		/// <summary>
		/// Converts a Lua table to the target type: an array, a dictionary, a collection or an object mapped by
		/// member names.
		/// </summary>
		private static object? ConvertTable(LuaTable table, Type targetType, Type actualType, LuaCallingContext? context)
		{
			if (actualType == typeof(object))
				return table;

			if (targetType.IsArray)
			{
				var elementType = targetType.GetElementType()!;
				var count = table.Length;
				var array = Array.CreateInstance(elementType, count);
				for (int i = 0; i < count; i++)
					array.SetValue(ToClrObject(table.Get(i + 1), elementType, context), i);
				return array;
			}

			if (TryConvertDictionary(table, actualType, context) is { } dictionary)
				return dictionary;

			if (actualType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(actualType))
				return ConvertCollection(table, actualType, context);

			if (LuaTableObjectMapper.TryMap(table, actualType, context, out var mapped))
				return mapped;

			throw new LuaRuntimeException($"Cannot convert a Lua table to '{targetType.Name}'.");
		}

		/// <summary>
		/// Converts a Lua table to a dictionary: every entry becomes a key/value pair, converted to the dictionary's
		/// key and value types.
		/// </summary>
		/// <returns>The dictionary, or <see langword="null"/> when the target type is not a dictionary.</returns>
		private static object? TryConvertDictionary(LuaTable table, Type targetType, LuaCallingContext? context)
		{
			var generic = FindInterface(targetType, typeof(IDictionary<,>))
				?? FindInterface(targetType, typeof(IReadOnlyDictionary<,>));

			if (generic is null && !typeof(IDictionary).IsAssignableFrom(targetType))
				return null;

			var keyType = typeof(object);
			var valueType = typeof(object);
			if (generic is not null)
			{
				var arguments = generic.GetGenericArguments();
				keyType = arguments[0];
				valueType = arguments[1];
			}

			var dictionaryType = typeof(Dictionary<,>).MakeGenericType(keyType, valueType);
			if (!targetType.IsAssignableFrom(dictionaryType))
				return null;

			var dictionary = (IDictionary)Activator.CreateInstance(dictionaryType)!;
			foreach (var entry in table.Entries)
			{
				var key = ToClrObject(entry.Key, keyType, context);
				if (key is null)
					continue;

				dictionary[key] = ToClrObject(entry.Value, valueType, context);
			}

			return dictionary;
		}

		/// <summary>
		/// Converts the array part of a Lua table to a collection: a list, a set or any concrete collection with an
		/// <c>Add</c>/<c>Enqueue</c>/<c>Push</c> method.
		/// </summary>
		private static object ConvertCollection(LuaTable table, Type targetType, LuaCallingContext? context)
		{
			var elementType = FindInterface(targetType, typeof(IEnumerable<>))?.GetGenericArguments()[0]
				?? typeof(object);

			var listType = typeof(List<>).MakeGenericType(elementType);
			var list = (IList)Activator.CreateInstance(listType)!;
			for (int i = 0; i < table.Length; i++)
				list.Add(ToClrObject(table.Get(i + 1), elementType, context));

			if (targetType.IsAssignableFrom(listType))
				return list;

			var setType = typeof(HashSet<>).MakeGenericType(elementType);
			if (targetType.IsAssignableFrom(setType))
			{
				var set = Activator.CreateInstance(setType)!;
				var add = setType.GetMethod("Add", new[] { elementType })!;
				foreach (var item in list)
					add.Invoke(set, new[] { item });
				return set;
			}

			if (targetType.IsClass && !targetType.IsAbstract
				&& targetType.GetConstructor(Type.EmptyTypes) is not null)
			{
				var add = targetType.GetMethod("Add", new[] { elementType })
					?? targetType.GetMethod("Enqueue", new[] { elementType })
					?? targetType.GetMethod("Push", new[] { elementType });

				if (add is not null)
				{
					var collection = Activator.CreateInstance(targetType)!;
					foreach (var item in list)
						add.Invoke(collection, new[] { item });
					return collection;
				}
			}

			throw new LuaRuntimeException($"Cannot convert a Lua table to '{targetType.Name}'.");
		}

		private static Type? FindInterface(Type type, Type openGeneric)
		{
			if (type.IsGenericType && type.GetGenericTypeDefinition() == openGeneric)
				return type;

			foreach (var candidate in type.GetInterfaces())
			{
				if (candidate.IsGenericType && candidate.GetGenericTypeDefinition() == openGeneric)
					return candidate;
			}

			return null;
		}

		/// <summary>
		/// Wraps a <see cref="Task"/> or <see cref="Task{TResult}"/> into a Lua task value.
		/// </summary>
		private static LuaValue WrapTask(Task task)
		{
			var taskType = task.GetType();
			if (taskType.IsGenericType && taskType.GetGenericTypeDefinition() == typeof(Task<>))
			{
				return LuaValue.FromTask(TransformTask(task));
			}

			return LuaValue.FromTask(RunUnitTask(task));
		}

		private static async Task<LuaValue[]> RunUnitTask(Task task)
		{
			await task.ConfigureAwait(false);
			return [];
		}

		private static async Task<LuaValue[]> TransformTask(Task task)
		{
			await task.ConfigureAwait(false);
			var resultProp = task.GetType().GetProperty("Result");
			var result = resultProp?.GetValue(task);
			// A Task<LuaValue[]> carries multiple return values, not one table.
			if (result is LuaValue[] values)
				return values;
			return [ToLuaValue(result)];
		}
	}
}
