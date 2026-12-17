using System;
using System.Collections;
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
		public static object? ToClrObject(this LuaValue value, Type targetType)
		{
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
				return Convert.ChangeType(b, actualType);
			if (value.TryGetNumber(out var num))
				return Convert.ChangeType(num, actualType);
			if (value.TryGetString(out var str))
				return Convert.ChangeType(str, actualType);

			if (value.TryGetTable(out var table))
			{
				if (targetType.IsArray)
				{
					var elementType = targetType.GetElementType()!;
					var count = table.Length;
					var array = Array.CreateInstance(elementType, count);
					for (int i = 0; i < count; i++)
						array.SetValue(ToClrObject(table.Get(i + 1), elementType), i);
					return array;
				}

				if (typeof(IDictionary).IsAssignableFrom(targetType))
					throw new NotSupportedException("Dictionary conversion from LuaTable not yet supported.");

				return table;
			}

			if (value.TryGetUserData(out var ud))
				return ud.Target;

			if (value.TryGetObject(out payload))
				return payload;

			if (value.TryGetTask(out var task))
				return task;

			return value;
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
