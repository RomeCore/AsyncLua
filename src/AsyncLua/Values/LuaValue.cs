using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace AsyncLua.Values
{
	/// <summary>
	/// An immutable Lua value: a type tag plus either an inline number or a reference payload.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Nil, boolean and number live entirely inside the struct, so they cost no allocation.
	/// Strings are the raw .NET <see cref="string"/>; tables, functions, userdata and threads are
	/// <see cref="LuaObject"/> instances; tasks are the .NET task itself.
	/// </para>
	/// <para>
	/// Nil is <c>default</c>, so an uninitialised field or array slot is already a valid Lua value.
	/// </para>
	/// </remarks>
	[StructLayout(LayoutKind.Auto)]
	public readonly struct LuaValue : IEquatable<LuaValue>
	{
		/// <summary>
		/// The Lua <c>nil</c> value.
		/// </summary>
		public static readonly LuaValue Nil = default;

		/// <summary>
		/// The Lua <c>true</c> value.
		/// </summary>
		public static readonly LuaValue True = new(LuaType.Boolean, 1, null);

		/// <summary>
		/// The Lua <c>false</c> value.
		/// </summary>
		public static readonly LuaValue False = new(LuaType.Boolean, 0, null);

		/// <summary>
		/// The empty Lua string.
		/// </summary>
		public static readonly LuaValue EmptyString = new(LuaType.String, 0, string.Empty);

		/// <summary>
		/// The Lua type tag of this value.
		/// </summary>
		public readonly LuaType Type;

		private readonly double _number;
		private readonly object? _reference;

		private LuaValue(LuaType type, double number, object? reference)
		{
			Type = type;
			_number = number;
			_reference = reference;
		}

		/// <summary>
		/// Creates a Lua boolean.
		/// </summary>
		public LuaValue(bool value) : this(LuaType.Boolean, value ? 1 : 0, null) { }

		/// <summary>
		/// Creates a Lua number.
		/// </summary>
		public LuaValue(double value) : this(LuaType.Number, value, null) { }

		/// <summary>
		/// Creates a Lua string.
		/// </summary>
		public LuaValue(string value)
			: this(LuaType.String, 0, value ?? throw new ArgumentNullException(nameof(value))) { }

		/// <summary>
		/// Creates a Lua table value.
		/// </summary>
		public LuaValue(LuaTable value)
			: this(LuaType.Table, 0, value ?? throw new ArgumentNullException(nameof(value))) { }

		/// <summary>
		/// Creates a Lua function value.
		/// </summary>
		public LuaValue(LuaFunction value)
			: this(LuaType.Function, 0, value ?? throw new ArgumentNullException(nameof(value))) { }

		/// <summary>
		/// Creates a Lua userdata value.
		/// </summary>
		public LuaValue(LuaUserData value)
			: this(LuaType.UserData, 0, value ?? throw new ArgumentNullException(nameof(value))) { }

		/// <summary>
		/// Creates a Lua thread value.
		/// </summary>
		public LuaValue(LuaThread value)
			: this(LuaType.Thread, 0, value ?? throw new ArgumentNullException(nameof(value))) { }

		/// <summary>
		/// Creates a Lua task value wrapping an awaitable .NET task.
		/// </summary>
		public LuaValue(Task<LuaValue[]> value)
			: this(LuaType.Task, 0, value ?? throw new ArgumentNullException(nameof(value))) { }

		/// <summary>
		/// Creates a Lua task value backed by a completion source that the host completes explicitly.
		/// </summary>
		public LuaValue(TaskCompletionSource<LuaValue[]> value)
			: this(LuaType.TaskSource, 0, value ?? throw new ArgumentNullException(nameof(value))) { }

		// ── Factories ────────────────────────────────────────────────────

		/// <summary>
		/// Creates a Lua boolean value.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static LuaValue FromBoolean(bool value) => value ? True : False;

		/// <summary>
		/// Creates a Lua number value.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static LuaValue FromNumber(double value) => new(value);

		/// <summary>
		/// Creates a Lua string value.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static LuaValue FromString(string value)
		{
			if (value is null)
				throw new ArgumentNullException(nameof(value));
			return value.Length == 0 ? EmptyString : new(value);
		}

		/// <summary>
		/// Creates a Lua table value.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static LuaValue FromTable(LuaTable value) => new(value);

		/// <summary>
		/// Creates a Lua function value.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static LuaValue FromFunction(LuaFunction value) => new(value);

		/// <summary>
		/// Creates a Lua userdata value.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static LuaValue FromUserData(LuaUserData value) => new(value);

		/// <summary>
		/// Creates a Lua thread value.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static LuaValue FromThread(LuaThread value) => new(value);

		/// <summary>
		/// Creates a Lua task value wrapping an awaitable .NET task.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static LuaValue FromTask(Task<LuaValue[]> value) => new(value);

		/// <summary>
		/// Creates a Lua task value backed by a completion source.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static LuaValue FromTaskSource(TaskCompletionSource<LuaValue[]> value) => new(value);

		/// <summary>
		/// Implicitly converts a .NET boolean to a Lua value.
		/// </summary>
		public static implicit operator LuaValue(bool value) => value ? True : False;

		/// <summary>
		/// Implicitly converts a .NET number to a Lua value.
		/// </summary>
		public static implicit operator LuaValue(double value) => new(value);

		/// <summary>
		/// Implicitly converts a .NET string to a Lua value.
		/// </summary>
		public static implicit operator LuaValue(string value) => FromString(value);

		/// <summary>
		/// Implicitly converts a table to a Lua value.
		/// </summary>
		public static implicit operator LuaValue(LuaTable value) => new(value);

		/// <summary>
		/// Implicitly converts a function to a Lua value.
		/// </summary>
		public static implicit operator LuaValue(LuaFunction value) => new(value);

		/// <summary>
		/// Implicitly converts userdata to a Lua value.
		/// </summary>
		public static implicit operator LuaValue(LuaUserData value) => new(value);

		/// <summary>
		/// Implicitly converts a thread to a Lua value.
		/// </summary>
		public static implicit operator LuaValue(LuaThread value) => new(value);

		/// <summary>
		/// Implicitly converts a task to a Lua value.
		/// </summary>
		public static implicit operator LuaValue(Task<LuaValue[]> value) => new(value);

		// ── Type information ─────────────────────────────────────────────

		/// <summary>
		/// Gets whether this value is <c>nil</c>.
		/// </summary>
		public bool IsNil => Type == LuaType.Nil;

		/// <summary>
		/// Gets the Lua type name as returned by the <c>type()</c> function.
		/// </summary>
		public string TypeName => Type switch
		{
			LuaType.Nil => "nil",
			LuaType.Boolean => "boolean",
			LuaType.Number => "number",
			LuaType.String => "string",
			LuaType.Table => "table",
			LuaType.Function => "function",
			LuaType.UserData => "userdata",
			LuaType.Thread => "thread",
			LuaType.Task or LuaType.TaskSource => "task",
			_ => "nil",
		};

		// ── Payload readers ──────────────────────────────────────────────

		/// <summary>
		/// Reads the boolean payload; fails for any other type.
		/// </summary>
		public bool TryGetBoolean(out bool value)
		{
			if (Type == LuaType.Boolean)
			{
				value = _number != 0;
				return true;
			}

			value = false;
			return false;
		}

		/// <summary>
		/// Reads the numeric payload; fails for any other type.
		/// </summary>
		public bool TryGetNumber(out double value)
		{
			if (Type == LuaType.Number)
			{
				value = _number;
				return true;
			}

			value = 0;
			return false;
		}

		/// <summary>
		/// Reads the string payload; fails for any other type.
		/// </summary>
		public bool TryGetString(out string value)
		{
			if (Type == LuaType.String)
			{
				value = (string)_reference!;
				return true;
			}

			value = null!;
			return false;
		}

		/// <summary>
		/// Reads the table payload; fails for any other type.
		/// </summary>
		public bool TryGetTable(out LuaTable value)
		{
			if (Type == LuaType.Table)
			{
				value = (LuaTable)_reference!;
				return true;
			}

			value = null!;
			return false;
		}

		/// <summary>
		/// Reads the function payload; fails for any other type.
		/// </summary>
		public bool TryGetFunction(out LuaFunction value)
		{
			if (Type == LuaType.Function)
			{
				value = (LuaFunction)_reference!;
				return true;
			}

			value = null!;
			return false;
		}

		/// <summary>
		/// Reads the userdata payload; fails for any other type.
		/// </summary>
		public bool TryGetUserData(out LuaUserData value)
		{
			if (Type == LuaType.UserData)
			{
				value = (LuaUserData)_reference!;
				return true;
			}

			value = null!;
			return false;
		}

		/// <summary>
		/// Reads the thread payload; fails for any other type.
		/// </summary>
		public bool TryGetThread(out LuaThread value)
		{
			if (Type == LuaType.Thread)
			{
				value = (LuaThread)_reference!;
				return true;
			}

			value = null!;
			return false;
		}

		/// <summary>
		/// Reads the task payload, resolving a completion source to its task; fails for any other type.
		/// </summary>
		public bool TryGetTask(out Task<LuaValue[]> value)
		{
			if (Type == LuaType.Task)
			{
				value = (Task<LuaValue[]>)_reference!;
				return true;
			}

			if (Type == LuaType.TaskSource)
			{
				value = ((TaskCompletionSource<LuaValue[]>)_reference!).Task;
				return true;
			}

			value = null!;
			return false;
		}

		/// <summary>
		/// Reads the completion source payload; fails for any other type.
		/// </summary>
		public bool TryGetTaskSource(out TaskCompletionSource<LuaValue[]> value)
		{
			if (Type == LuaType.TaskSource)
			{
				value = (TaskCompletionSource<LuaValue[]>)_reference!;
				return true;
			}

			value = null!;
			return false;
		}

		/// <summary>
		/// Reads the heap object behind a table, function, userdata or thread; fails for scalars and tasks.
		/// </summary>
		public bool TryGetObject(out LuaObject value)
		{
			if (Type is LuaType.Table or LuaType.Function or LuaType.UserData or LuaType.Thread)
			{
				value = (LuaObject)_reference!;
				return true;
			}

			value = null!;
			return false;
		}

		/// <summary>
		/// Returns the boolean payload or throws if this value is not a boolean.
		/// </summary>
		public bool AsBoolean() => Type == LuaType.Boolean
			? _number != 0
			: throw new InvalidOperationException($"Value is {TypeName}, not a boolean.");

		/// <summary>
		/// Returns the number payload or throws if this value is not a number.
		/// </summary>
		public double AsNumber() => Type == LuaType.Number
			? _number
			: throw new InvalidOperationException($"Value is {TypeName}, not a number.");

		/// <summary>
		/// Returns the numeric payload without checking the type tag.
		/// </summary>
		/// <remarks>
		/// The caller must have checked that <see cref="Type"/> is <see cref="LuaType.Number"/>;
		/// any other value yields a meaningless number.
		/// </remarks>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public double AsNumberUnsafe() => _number;

		/// <summary>
		/// Returns the boolean payload without checking the type tag.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool AsBooleanUnsafe() => _number != 0;

		/// <summary>
		/// Returns the string payload without checking the type tag.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public string AsStringUnsafe() => Unsafe.As<string>(_reference!);

		/// <summary>
		/// Returns the table payload without checking the type tag.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public LuaTable AsTableUnsafe() => Unsafe.As<LuaTable>(_reference!);

		/// <summary>
		/// Returns the function payload without checking the type tag.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public LuaFunction AsFunctionUnsafe() => Unsafe.As<LuaFunction>(_reference!);

		/// <summary>
		/// Returns the userdata payload without checking the type tag.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public LuaUserData AsUserDataUnsafe() => Unsafe.As<LuaUserData>(_reference!);

		/// <summary>
		/// Returns the thread payload without checking the type tag.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public LuaThread AsThreadUnsafe() => Unsafe.As<LuaThread>(_reference!);

		/// <summary>
		/// Returns the task payload without checking the type tag; valid for <see cref="LuaType.Task"/> only.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public Task<LuaValue[]> AsTaskUnsafe() => Unsafe.As<Task<LuaValue[]>>(_reference!);

		/// <summary>
		/// Returns the task completion source payload without checking the type tag.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public TaskCompletionSource<LuaValue[]> AsTaskSourceUnsafe() => Unsafe.As<TaskCompletionSource<LuaValue[]>>(_reference!);

		/// <summary>
		/// Returns the heap object payload without checking the type tag; valid for table, function, userdata and thread.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public LuaObject AsObjectUnsafe() => Unsafe.As<LuaObject>(_reference!);

		/// <summary>
		/// Returns the string payload or throws if this value is not a string.
		/// </summary>
		public string AsString() => Type == LuaType.String
			? AsStringUnsafe()
			: throw new InvalidOperationException($"Value is {TypeName}, not a string.");

		/// <summary>
		/// Returns the table payload or throws if this value is not a table.
		/// </summary>
		public LuaTable AsTable() => Type == LuaType.Table
			? AsTableUnsafe()
			: throw new InvalidOperationException($"Value is {TypeName}, not a table.");

		/// <summary>
		/// Returns the function payload or throws if this value is not a function.
		/// </summary>
		public LuaFunction AsFunction() => Type == LuaType.Function
			? AsFunctionUnsafe()
			: throw new InvalidOperationException($"Value is {TypeName}, not a function.");

		/// <summary>
		/// Returns the userdata payload or throws if this value is not userdata.
		/// </summary>
		public LuaUserData AsUserData() => Type == LuaType.UserData
			? AsUserDataUnsafe()
			: throw new InvalidOperationException($"Value is {TypeName}, not userdata.");

		/// <summary>
		/// Returns the thread payload or throws if this value is not a thread.
		/// </summary>
		public LuaThread AsThread() => Type == LuaType.Thread
			? AsThreadUnsafe()
			: throw new InvalidOperationException($"Value is {TypeName}, not a thread.");

		/// <summary>
		/// Returns the task payload or throws if this value is not a task.
		/// </summary>
		public Task<LuaValue[]> AsTask() => Type switch
		{
			LuaType.Task => AsTaskUnsafe(),
			LuaType.TaskSource => AsTaskSourceUnsafe().Task,
			_ => throw new InvalidOperationException($"Value is {TypeName}, not a task."),
		};

		/// <summary>
		/// Returns the completion source payload or throws if this value is not a task source.
		/// </summary>
		public TaskCompletionSource<LuaValue[]> AsTaskSource() => Type == LuaType.TaskSource
			? AsTaskSourceUnsafe()
			: throw new InvalidOperationException($"Value is {TypeName}, not a task source.");

		/// <summary>
		/// Returns the heap object payload or throws if this value is a scalar or a task.
		/// </summary>
		public LuaObject AsObject() => Type is LuaType.Table or LuaType.Function or LuaType.UserData or LuaType.Thread
			? AsObjectUnsafe()
			: throw new InvalidOperationException($"Value is {TypeName}, not a Lua object.");

		// ── Conversions ──────────────────────────────────────────────────

		/// <summary>
		/// Evaluates the value in a Lua boolean context: only <c>nil</c> and <c>false</c> are falsy.
		/// </summary>
		public bool ToBoolean() => Type switch
		{
			LuaType.Nil => false,
			LuaType.Boolean => _number != 0,
			// A NaN number stays falsy here, matching the previous LuaNumber behaviour.
			LuaType.Number => !double.IsNaN(_number),
			_ => true,
		};

		/// <summary>
		/// Attempts to convert this value to a .NET <see cref="double"/>.
		/// </summary>
		public bool TryToNumber(out double value)
		{
			if (Type == LuaType.Number)
			{
				value = _number;
				return true;
			}

			if (Type == LuaType.String)
			{
				var text = ((string)_reference!).Trim();
				if (text.Length == 0)
				{
					value = default;
					return false;
				}

				if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
				{
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
					if (long.TryParse(text.AsSpan(2),
							NumberStyles.HexNumber,
							CultureInfo.InvariantCulture,
							out var hexValue))
					{
						value = hexValue;
						return true;
					}
#else
					if (long.TryParse(text.Substring(2),
							NumberStyles.HexNumber,
							CultureInfo.InvariantCulture,
							out var hexValue))
					{
						value = hexValue;
						return true;
					}
#endif

					value = default;
					return false;
				}

				return double.TryParse(text,
					NumberStyles.Float | NumberStyles.AllowThousands,
					CultureInfo.InvariantCulture,
					out value);
			}

			value = default;
			return false;
		}

		/// <summary>
		/// Converts this value to a <see cref="double"/>, or returns <see langword="null"/> if it is not numeric.
		/// </summary>
		public double? TryToNumber() => TryToNumber(out var result) ? result : null;

		/// <summary>
		/// Attempts to convert this value to a .NET <see cref="string"/>.
		/// </summary>
		public bool TryToString(out string value)
		{
			switch (Type)
			{
				case LuaType.Nil:
					value = "nil";
					return true;
				case LuaType.Boolean:
					value = _number != 0 ? "true" : "false";
					return true;
				case LuaType.Number:
					value = _number.ToString("G", CultureInfo.InvariantCulture);
					return true;
				case LuaType.String:
					value = Unsafe.As<string>(_reference!);
					return true;
				default:
					value = null!;
					return false;
			}
		}

		/// <summary>
		/// Converts this value to a <see cref="string"/>, or returns <see langword="null"/> if it has no string form.
		/// </summary>
		public string? TryToString() => TryToString(out var result) ? result : null;

		/// <summary>
		/// Attempts to read unwrapped value from userdata, if any.
		/// </summary>
		public object UnwrapUserData() => Type == LuaType.UserData ? AsUserDataUnsafe().Target : throw new InvalidOperationException($"Value is {TypeName}, not userdata.");

		/// <summary>
		/// Attempts to read unwrapped value from userdata, if any.
		/// </summary>
		public object? TryUnwrapUserData() => Type == LuaType.UserData ? AsUserDataUnsafe().Target : null;

		/// <summary>
		/// Attempts to read this value as a CLR value of type <typeparamref name="T"/>.
		/// </summary>
		/// <typeparam name="T">The CLR type to read.</typeparam>
		/// <param name="value">The converted value when the read succeeds; otherwise <see langword="default"/>.</param>
		/// <returns><see langword="true"/> when the value can be represented as <typeparamref name="T"/>; otherwise <see langword="false"/>.</returns>
		/// <remarks>
		/// Integers and decimals are accepted only when the number is exact and in range. Numeric strings are parsed for numeric targets.
		/// A userdata is read as its target CLR object when the requested type matches; <see cref="object"/> yields the Lua payload.
		/// </remarks>
		public bool TryRead<T>(out T value)
		{
			var targetType = typeof(T);

			if (targetType == typeof(LuaValue))
			{
				var self = this;
				value = Unsafe.As<LuaValue, T>(ref self);
				return true;
			}

			var underlying = Nullable.GetUnderlyingType(targetType);
			if (underlying is not null)
			{
				if (Type == LuaType.Nil)
				{
					value = default!;
					return true;
				}

				if (TryRead(underlying, out var boxedNullable) && boxedNullable is not null)
				{
					value = (T)Activator.CreateInstance(targetType, boxedNullable)!;
					return true;
				}

				value = default!;
				return false;
			}

			if (targetType == typeof(object))
			{
				if (TryReadObject(out var boxed))
				{
					value = (T)boxed!;
					return true;
				}

				value = default!;
				return false;
			}

			switch (Type)
			{
				case LuaType.Boolean:
					if (targetType == typeof(bool))
					{
						var boolean = _number != 0;
						value = Unsafe.As<bool, T>(ref boolean);
						return true;
					}
					break;
				case LuaType.Number:
					if (TryReadNumber(_number, targetType, out value))
						return true;
					break;
				case LuaType.String:
					if (targetType == typeof(string))
					{
						value = (T)(object)AsStringUnsafe();
						return true;
					}
					if (IsNumericType(targetType) && TryToNumber(out var parsed) && TryReadNumber(parsed, targetType, out value))
						return true;
					break;
				case LuaType.Table:
				case LuaType.Function:
				case LuaType.UserData:
				case LuaType.Thread:
					{
						var obj = AsObjectUnsafe();
						if (obj is T typedObject)
						{
							value = typedObject;
							return true;
						}

						if (Type == LuaType.UserData)
						{
							var target = AsUserDataUnsafe().Target;
							if (target is T typedTarget)
							{
								value = typedTarget;
								return true;
							}
						}
						break;
					}
				case LuaType.Task:
				case LuaType.TaskSource:
					{
						if (Type == LuaType.Task)
						{
							if (AsTaskUnsafe() is T typedTask)
							{
								value = typedTask;
								return true;
							}
						}
						else
						{
							var source = AsTaskSourceUnsafe();
							if (source is T typedSource)
							{
								value = typedSource;
								return true;
							}
							if (source.Task is T typedTask)
							{
								value = typedTask;
								return true;
							}
						}
						break;
					}
			}

			value = default!;
			return false;
		}

		/// <summary>
		/// Reads this value as a CLR value of type <typeparamref name="T"/>.
		/// </summary>
		/// <typeparam name="T">The CLR type to read.</typeparam>
		/// <returns>The converted value.</returns>
		/// <exception cref="InvalidOperationException">Thrown when the value cannot be read as <typeparamref name="T"/>.</exception>
		public T Read<T>()
		{
			if (TryRead<T>(out var value))
				return value;

			throw new InvalidOperationException($"Cannot read a Lua value of type '{TypeName}' as {typeof(T).FullName ?? typeof(T).Name}.");
		}

		/// <summary>
		/// Attempts to read this value as a CLR value of the specified type.
		/// </summary>
		/// <param name="targetType">The CLR type to read.</param>
		/// <param name="value">The converted value when the read succeeds; otherwise <see langword="null"/>.</param>
		/// <returns><see langword="true"/> when the value can be represented as <paramref name="targetType"/>; otherwise <see langword="false"/>.</returns>
		public bool TryRead(Type targetType, out object? value)
		{
			if (targetType is null)
				throw new ArgumentNullException(nameof(targetType));

			if (targetType == typeof(LuaValue))
			{
				value = this;
				return true;
			}

			var underlying = Nullable.GetUnderlyingType(targetType);
			if (underlying is not null)
			{
				if (Type == LuaType.Nil)
				{
					value = null;
					return true;
				}

				if (TryRead(underlying, out var inner))
				{
					value = inner;
					return true;
				}

				value = null;
				return false;
			}

			if (targetType == typeof(object))
				return TryReadObject(out value);

			switch (Type)
			{
				case LuaType.Boolean:
					if (targetType == typeof(bool))
					{
						value = _number != 0;
						return true;
					}
					break;
				case LuaType.Number:
					if (TryConvertNumber(_number, targetType, out value))
						return true;
					break;
				case LuaType.String:
					if (targetType == typeof(string))
					{
						value = AsStringUnsafe();
						return true;
					}
					if (IsNumericType(targetType) && TryToNumber(out var parsed) && TryConvertNumber(parsed, targetType, out value))
						return true;
					break;
				case LuaType.Table:
				case LuaType.Function:
				case LuaType.UserData:
				case LuaType.Thread:
					{
						var obj = AsObjectUnsafe();
						if (targetType.IsInstanceOfType(obj))
						{
							value = obj;
							return true;
						}

						if (Type == LuaType.UserData)
						{
							var target = AsUserDataUnsafe().Target;
							if (targetType.IsInstanceOfType(target))
							{
								value = target;
								return true;
							}
						}
						break;
					}
				case LuaType.Task:
				case LuaType.TaskSource:
					{
						if (Type == LuaType.Task)
						{
							var task = AsTaskUnsafe();
							if (targetType.IsInstanceOfType(task))
							{
								value = task;
								return true;
							}
						}
						else
						{
							var source = AsTaskSourceUnsafe();
							if (targetType.IsInstanceOfType(source))
							{
								value = source;
								return true;
							}
							if (targetType.IsInstanceOfType(source.Task))
							{
								value = source.Task;
								return true;
							}
						}
						break;
					}
			}

			value = null;
			return false;
		}

		/// <summary>
		/// Reads this value as a CLR value of the specified type.
		/// </summary>
		/// <param name="targetType">The CLR type to read.</param>
		/// <returns>The converted value.</returns>
		/// <exception cref="InvalidOperationException">Thrown when the value cannot be read as <paramref name="targetType"/>.</exception>
		public object? Read(Type targetType)
		{
			if (TryRead(targetType, out var value))
				return value;

			throw new InvalidOperationException($"Cannot read a Lua value of type '{TypeName}' as {targetType.FullName ?? targetType.Name}.");
		}

		private bool TryReadObject(out object? value)
		{
			switch (Type)
			{
				case LuaType.Boolean:
					value = _number != 0;
					return true;
				case LuaType.Number:
					value = _number;
					return true;
				case LuaType.String:
					value = AsStringUnsafe();
					return true;
				case LuaType.Table:
					value = AsTableUnsafe();
					return true;
				case LuaType.Function:
					value = AsFunctionUnsafe();
					return true;
				case LuaType.UserData:
					value = AsUserDataUnsafe();
					return true;
				case LuaType.Thread:
					value = AsThreadUnsafe();
					return true;
				case LuaType.Task:
					value = AsTaskUnsafe();
					return true;
				case LuaType.TaskSource:
					value = AsTaskSourceUnsafe().Task;
					return true;
				default:
					value = null;
					return false;
			}
		}

		private static bool TryReadNumber<T>(double number, Type targetType, out T value)
		{
			if (targetType == typeof(double))
			{
				var converted = number;
				value = Unsafe.As<double, T>(ref converted);
				return true;
			}

			if (targetType == typeof(float))
			{
				var converted = (float)number;
				value = Unsafe.As<float, T>(ref converted);
				return true;
			}

			if (targetType == typeof(decimal))
			{
				if (!IsDecimalInRange(number))
				{
					value = default!;
					return false;
				}

				var converted = (decimal)number;
				value = Unsafe.As<decimal, T>(ref converted);
				return true;
			}

			if (targetType == typeof(int))
			{
				if (!IsIntegerInRange(number, int.MinValue, 2147483648.0))
				{
					value = default!;
					return false;
				}

				var converted = (int)number;
				value = Unsafe.As<int, T>(ref converted);
				return true;
			}

			if (targetType == typeof(uint))
			{
				if (!IsIntegerInRange(number, 0, 4294967296.0))
				{
					value = default!;
					return false;
				}

				var converted = (uint)number;
				value = Unsafe.As<uint, T>(ref converted);
				return true;
			}

			if (targetType == typeof(long))
			{
				if (!IsIntegerInRange(number, -9223372036854775808.0, 9223372036854775808.0))
				{
					value = default!;
					return false;
				}

				var converted = (long)number;
				value = Unsafe.As<long, T>(ref converted);
				return true;
			}

			if (targetType == typeof(ulong))
			{
				if (!IsIntegerInRange(number, 0, 18446744073709551616.0))
				{
					value = default!;
					return false;
				}

				var converted = (ulong)number;
				value = Unsafe.As<ulong, T>(ref converted);
				return true;
			}

			if (targetType == typeof(short))
			{
				if (!IsIntegerInRange(number, short.MinValue, 32768.0))
				{
					value = default!;
					return false;
				}

				var converted = (short)number;
				value = Unsafe.As<short, T>(ref converted);
				return true;
			}

			if (targetType == typeof(ushort))
			{
				if (!IsIntegerInRange(number, 0, 65536.0))
				{
					value = default!;
					return false;
				}

				var converted = (ushort)number;
				value = Unsafe.As<ushort, T>(ref converted);
				return true;
			}

			if (targetType == typeof(sbyte))
			{
				if (!IsIntegerInRange(number, sbyte.MinValue, 128.0))
				{
					value = default!;
					return false;
				}

				var converted = (sbyte)number;
				value = Unsafe.As<sbyte, T>(ref converted);
				return true;
			}

			if (targetType == typeof(byte))
			{
				if (!IsIntegerInRange(number, 0, 256.0))
				{
					value = default!;
					return false;
				}

				var converted = (byte)number;
				value = Unsafe.As<byte, T>(ref converted);
				return true;
			}

			value = default!;
			return false;
		}

		private static bool TryConvertNumber(double number, Type targetType, out object? value)
		{
			if (targetType == typeof(double))
			{
				value = number;
				return true;
			}

			if (targetType == typeof(float))
			{
				value = (float)number;
				return true;
			}

			if (targetType == typeof(decimal))
			{
				if (IsDecimalInRange(number))
				{
					value = (decimal)number;
					return true;
				}

				value = null;
				return false;
			}

			if (targetType == typeof(int))
			{
				if (IsIntegerInRange(number, int.MinValue, 2147483648.0))
				{
					value = (int)number;
					return true;
				}

				value = null;
				return false;
			}

			if (targetType == typeof(uint))
			{
				if (IsIntegerInRange(number, 0, 4294967296.0))
				{
					value = (uint)number;
					return true;
				}

				value = null;
				return false;
			}

			if (targetType == typeof(long))
			{
				if (IsIntegerInRange(number, -9223372036854775808.0, 9223372036854775808.0))
				{
					value = (long)number;
					return true;
				}

				value = null;
				return false;
			}

			if (targetType == typeof(ulong))
			{
				if (IsIntegerInRange(number, 0, 18446744073709551616.0))
				{
					value = (ulong)number;
					return true;
				}

				value = null;
				return false;
			}

			if (targetType == typeof(short))
			{
				if (IsIntegerInRange(number, short.MinValue, 32768.0))
				{
					value = (short)number;
					return true;
				}

				value = null;
				return false;
			}

			if (targetType == typeof(ushort))
			{
				if (IsIntegerInRange(number, 0, 65536.0))
				{
					value = (ushort)number;
					return true;
				}

				value = null;
				return false;
			}

			if (targetType == typeof(sbyte))
			{
				if (IsIntegerInRange(number, sbyte.MinValue, 128.0))
				{
					value = (sbyte)number;
					return true;
				}

				value = null;
				return false;
			}

			if (targetType == typeof(byte))
			{
				if (IsIntegerInRange(number, 0, 256.0))
				{
					value = (byte)number;
					return true;
				}

				value = null;
				return false;
			}

			value = null;
			return false;
		}

		private static bool IsNumericType(Type type) =>
			type == typeof(double) || type == typeof(float) || type == typeof(decimal)
			|| type == typeof(sbyte) || type == typeof(byte) || type == typeof(short) || type == typeof(ushort)
			|| type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong);

		private static bool IsIntegerInRange(double value, double min, double maxExclusive) =>
			Math.Truncate(value) == value && value >= min && value < maxExclusive;

		private static bool IsDecimalInRange(double value) =>
			!double.IsNaN(value) && value > -79228162514264337593543950336.0 && value < 79228162514264337593543950336.0;

		/// <inheritdoc />
		public override string ToString()
		{
			switch (Type)
			{
				case LuaType.Nil:
					return "nil";
				case LuaType.Boolean:
					return _number != 0 ? "true" : "false";
				case LuaType.Number:
					return FormatNumber(_number);
				case LuaType.String:
					return (string)_reference!;
				case LuaType.Task:
				case LuaType.TaskSource:
					return FormatTask();
				default:
					return _reference!.ToString() ?? TypeName;
			}
		}

		private string FormatTask()
		{
			var task = TryGetTask(out var t) ? t : null;
			if (task is null)
				return "task: nil";

			return task.Status switch
			{
				TaskStatus.RanToCompletion => $"task: completed ({task.Result.Length} result(s))",
				TaskStatus.Faulted => "task: faulted",
				TaskStatus.Canceled => "task: canceled",
				_ => "task: pending",
			};
		}

		private static string FormatNumber(double value)
		{
			// Lua prints numbers in a specific format:
			// integers without decimal point, NaN as "nan", Infinity as "inf"
			if (double.IsNaN(value))
				return "nan";
			if (double.IsPositiveInfinity(value))
				return "inf";
			if (double.IsNegativeInfinity(value))
				return "-inf";

			if (value == Math.Floor(value))
				return ((long)value).ToString(CultureInfo.InvariantCulture);

			return value.ToString("G", CultureInfo.InvariantCulture);
		}

		// ── Equality ─────────────────────────────────────────────────────

		/// <inheritdoc />
		public bool Equals(LuaValue other)
		{
			if (other.Type != Type)
				return false;

			return Type switch
			{
				LuaType.Nil => true,
				LuaType.Boolean or LuaType.Number => _number == other._number,
				LuaType.String => string.Equals((string)_reference!, (string)other._reference!, StringComparison.Ordinal),
				LuaType.UserData => ReferenceEquals(
					((LuaUserData)_reference!).Target,
					((LuaUserData)other._reference!).Target),
				_ => ReferenceEquals(_reference, other._reference),
			};
		}

		/// <inheritdoc />
		public override bool Equals(object? obj) => obj is LuaValue other && Equals(other);

		/// <inheritdoc />
		public override int GetHashCode() => Type switch
		{
			LuaType.Nil => 0,
			LuaType.Boolean => _number != 0 ? 1 : 0,
			LuaType.Number => _number.GetHashCode(),
			LuaType.String => _reference!.GetHashCode(),
			LuaType.UserData => RuntimeHelpers.GetHashCode(((LuaUserData)_reference!).Target),
			_ => RuntimeHelpers.GetHashCode(_reference!),
		};

		/// <summary>
		/// Determines whether two Lua values are equal.
		/// </summary>
		public static bool operator ==(LuaValue left, LuaValue right) => left.Equals(right);

		/// <summary>
		/// Determines whether two Lua values are not equal.
		/// </summary>
		public static bool operator !=(LuaValue left, LuaValue right) => !left.Equals(right);
	}
}
