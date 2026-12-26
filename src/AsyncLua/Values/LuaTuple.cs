using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace AsyncLua.Values
{
	/// <summary>
	/// Decomposes CLR tuples (<see cref="ValueTuple{T1}"/> and <see cref="Tuple{T1}"/>) into several Lua return
	/// values, so a C# method can return a pair without boxing it into a single userdata.
	/// </summary>
	public static class LuaTuple
	{
		/// <summary>
		/// Tries to turn a returned object into the Lua values its tuple members stand for.
		/// </summary>
		/// <param name="value">The value a method returned.</param>
		/// <param name="results">The values to hand to Lua when <paramref name="value"/> is a tuple.</param>
		/// <returns><see langword="true"/> when <paramref name="value"/> is a tuple.</returns>
		public static bool TryDecompose(object? value, out LuaValue[] results)
		{
			if (value is null || !IsTupleType(value.GetType()))
			{
				results = [];
				return false;
			}

			var values = new List<LuaValue>();
			Append(value, values);
			results = [.. values];
			return true;
		}

		/// <summary>
		/// Appends the members of one tuple, flattening a <c>Rest</c> tuple of the eighth and further items.
		/// </summary>
		private static void Append(object? value, List<LuaValue> results)
		{
			if (value is null || !IsTupleType(value.GetType()))
			{
				results.Add(LuaValueConverter.ToLuaValue(value));
				return;
			}

			var type = value.GetType();
			var members = new List<(int Order, bool IsRest, object? Item)>();

			// ValueTuple stores its items in public fields, Tuple in public properties.
			foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
			{
				if (TryGetOrder(field.Name, out var order, out var isRest))
					members.Add((order, isRest, field.GetValue(value)));
			}

			foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
			{
				if (property.GetIndexParameters().Length == 0 && TryGetOrder(property.Name, out var order, out var isRest))
					members.Add((order, isRest, property.GetValue(value)));
			}

			foreach (var (_, _, item) in members.OrderBy(m => m.Order))
			{
				// A nested tuple (including the Rest of an eight-plus tuple) flattens into the same result list.
				if (item is not null && IsTupleType(item.GetType()))
					Append(item, results);
				else
					results.Add(LuaValueConverter.ToLuaValue(item));
			}
		}

		private static bool TryGetOrder(string name, out int order, out bool isRest)
		{
			isRest = name == "Rest";
			if (isRest)
			{
				order = int.MaxValue;
				return true;
			}

			if (name.StartsWith("Item", StringComparison.Ordinal) && int.TryParse(name.Substring(4), out order))
				return true;

			order = 0;
			return false;
		}

		private static bool IsTupleType(Type type)
		{
			if (!type.IsGenericType)
				return false;

			var definition = type.GetGenericTypeDefinition();
			return definition.Namespace == "System"
				&& (definition.Name.StartsWith("ValueTuple`", StringComparison.Ordinal)
					|| definition.Name.StartsWith("Tuple`", StringComparison.Ordinal));
		}
	}
}
