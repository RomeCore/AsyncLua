using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using AsyncLua.Values;
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_1_OR_GREATER
using LuaResultTask = System.Threading.Tasks.ValueTask<AsyncLua.Values.LuaValue[]>;
#else
using LuaResultTask = System.Threading.Tasks.Task<AsyncLua.Values.LuaValue[]>;
#endif

namespace AsyncLua.Interpreting
{
	/// <summary>
	/// Executes compiled Lua function prototypes using a register-based VM.
	/// </summary>
	public static class AsyncLuaInterpreter
	{
		/// <summary>
		/// Default maximum call stack depth.
		/// </summary>
		public const int DefaultMaxStackSize = 1024;

		/// <summary>
		/// How many instructions run between cancellation checks.
		/// </summary>
		/// <remarks>
		/// Polling the token on every instruction calls <c>ThrowIfCancellationRequested</c> from the
		/// dispatch loop, and its throw path keeps it from being inlined. Amortizing the check keeps
		/// cancellation latency within one instruction batch.
		/// </remarks>
		private const int CancellationCheckInterval = 64;

		/// <summary>
		/// Executes the specified function prototype and returns all results as a <see cref="LuaValue[]"/>.
		/// </summary>
		/// <param name="function">The function prototype to execute.</param>
		/// <param name="context">The global environment table.</param>
		/// <returns>
		/// A <see cref="LuaValue[]"/> containing all return values.
		/// Use <see cref="LuaValue[].First"/> to get the first value in single-return contexts.
		/// </returns>
		public static LuaValue[] Call(FunctionPrototype function, LuaCallingContext context)
		{
			return CallInternal(function, context, async: false).GetAwaiter().GetResult();
		}

		/// <summary>
		/// Executes the specified function prototype asynchronously and returns all results as a <see cref="LuaValue[]"/>.
		/// Required for functions that use <see cref="OpCode.AWAIT"/>.
		/// </summary>
		/// <param name="function">The function prototype to execute.</param>
		/// <param name="context">The global environment table.</param>
		/// <returns>
		/// A task that resolves to a <see cref="LuaValue[]"/> containing all return values.
		/// </returns>
		public static Task<LuaValue[]> CallAsync(FunctionPrototype function, LuaCallingContext context)
		{
			return ToTask(CallInternal(function, context, async: true));
		}

		private static Task<LuaValue[]> ToTask(LuaResultTask result)
		{
#if NETSTANDARD2_0
			return result;
#else
			return result.AsTask();
#endif
		}

		/// <summary>
		/// Executes a function prototype with pre-filled arguments and an optional closure.
		/// Used by <see cref="LuaNativeFunction.InvokeAsync"/> and the CALL handler for async bytecode functions.
		/// </summary>
		internal static Task<LuaValue[]> ExecuteAsync(
			FunctionPrototype function,
			LuaCallingContext context,
			LuaValue[] args,
			LuaNativeFunction? closure = null)
		{
			return ToTask(CallInternal(function, context, async: true, initialArgs: args, initialClosure: closure));
		}

		private static async LuaResultTask CallInternal(
			FunctionPrototype function,
			LuaCallingContext context,
			bool async,
			LuaValue[]? initialArgs = null,
			LuaNativeFunction? initialClosure = null,
			int depth = 0)
		{
			int maxStackSize = context.Settings.MaxStackSize;
			if (maxStackSize <= 0)
				throw new ArgumentException("Max stack size must be greater than zero.", nameof(maxStackSize));

			int pc = 0;
			int cancellationCheckCountdown = CancellationCheckInterval;
			var lockedObjects = new Stack<object>();
			var tryHandlers = new Stack<TryHandlerInfo>();

			var frame = new CallStackFrame(function)
			{
				Closure = initialClosure,
				// `load` can bind a chunk to its own _ENV; the call uses the closure's environment then.
				Globals = initialClosure?.Environment
			};
			var registers = frame.Registers;
			var constants = frame.Function.Constants;
			var instructions = frame.Function.Instructions;

			// Fill registers: initial args first, then nil for the rest.
			if (initialArgs != null)
			{
				int copyCount = Math.Min(initialArgs.Length, registers.Length);
				for (int i = 0; i < copyCount; i++)
					registers[i] = initialArgs[i];
				for (int i = copyCount; i < registers.Length; i++)
					registers[i] = LuaValue.Nil;
				frame.RegisterTop = copyCount;

				// Handle varargs for the initial call.
				if (function.IsVararg)
				{
					byte fixedCount = function.ParameterCount;
					int extraCount = initialArgs.Length - fixedCount;
					if (extraCount > 0)
					{
						var varArgs = new LuaValue[extraCount];
						for (int i = 0; i < extraCount; i++)
							varArgs[i] = initialArgs[fixedCount + i];
						frame.VarArgs = varArgs;
					}
					else
					{
						frame.VarArgs = Array.Empty<LuaValue>();
					}
				}
			}
			else
			{
				for (int i = 0; i < registers.Length; i++)
					registers[i] = LuaValue.Nil;
			}

			try
			{
				while (true)
				{
					try
					{
						if (--cancellationCheckCountdown <= 0)
						{
							cancellationCheckCountdown = CancellationCheckInterval;
							context.CancellationToken.ThrowIfCancellationRequested();
						}

						var inst = instructions[pc];

						switch (inst.Code)
						{
							case OpCode.JMP:
								{
									pc += GetSignedOffset(inst);
									break;
								}

							case OpCode.JMPIF:
								{
									if (registers[inst.A].ToBoolean())
										pc += GetSignedOffset(inst);
									else
										pc++;
									break;
								}

							case OpCode.NEWTABLE:
								{
									registers[inst.A] = new LuaTable();
									pc++;
									break;
								}

							case OpCode.GETTABLE:
								{
									var key = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									var table = registers[inst.B];

									// Walk the __index chain to resolve the key.
									var current = table;
									while (true)
									{
										// Try direct table access first.
										if (current.TryGetTable(out var curTbl))
										{
											var result = curTbl.Get(key);
											if (result.Type != LuaType.Nil)
											{
												registers[inst.A] = result;
												pc++;
												break;
											}
										}

										// Key not found — try __index metamethod.
										var index = GetMetamethod(context.State, current, LuaMetatableEvent.Index);
										if (index.Type == LuaType.Nil)
										{
											// No __index — return nil (or error if not a table or userdata).
											if (current.Type is LuaType.Table or LuaType.UserData)
												registers[inst.A] = LuaValue.Nil;
											else
												throw RuntimeError($"Cannot index a value from '{current.TypeName}' (must be a table or have __index metamethod).", frame.Function, pc);
											pc++;
											break;
										}

										if (index.TryGetFunction(out var func))
										{
											LuaValue[] mmResult;
											if (async)
												mmResult = await func.InvokeAsync(context, new[] { current, key });
											else
												mmResult = func.Invoke(context, new[] { current, key });
											registers[inst.A] = mmResult.Length > 0 ? mmResult[0] : LuaValue.Nil;
											pc++;
											break;
										}

										if (index.TryGetTable(out var indexTable))
										{
											// Chain to the index table and continue the loop.
											current = indexTable;
											continue;
										}

										// __index is some other non-nil, non-function, non-table value — return nil.
										registers[inst.A] = LuaValue.Nil;
										pc++;
										break;
									}

									break;
								}

							case OpCode.SETTABLE:
								{
									var key = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var value = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									var table = registers[inst.A];

									if (table.TryGetTable(out var tbl))
									{
										// __newindex is only invoked when the key does NOT already exist.
										bool keyExists = tbl.ContainsKey(key);

										if (keyExists)
										{
											tbl.Set(key, value);
										}
										else
										{
											var newIndex = GetMetamethod(context.State, table, LuaMetatableEvent.NewIndex);
											if (newIndex.TryGetFunction(out var func))
											{
												if (async)
													await func.InvokeAsync(context, new[] { table, key, value });
												else
													func.Invoke(context, new[] { table, key, value });
											}
											else
											{
												tbl.Set(key, value);
											}
										}
									}
									else
									{
										var newIndex = GetMetamethod(context.State, table, LuaMetatableEvent.NewIndex);
										if (newIndex.TryGetFunction(out var func))
										{
											if (async)
												await func.InvokeAsync(context, new[] { table, key, value });
											else
												func.Invoke(context, new[] { table, key, value });
										}
										else
										{
											throw RuntimeError($"Cannot set a value into '{table.TypeName}' (must be a table or have __newindex metamethod).", frame.Function, pc);
										}
									}

									pc++;
									break;
								}

							case OpCode.SETLIST:
								{
									var table = registers[inst.A];
									if (!table.TryGetTable(out var tbl))
										throw RuntimeError("SETLIST: operand A must be a table.", frame.Function, pc);

									// B is a constant pool index (KB flag must be set) pointing to the start index.
									if (!inst.Flags.HasFlag(OpFlags.KB))
										throw RuntimeError("SETLIST: KB flag must be set; B must be a constant index.", frame.Function, pc);
									var startIndexValue = constants[inst.B];
									if (!startIndexValue.TryToNumber(out var startIndex))
										throw RuntimeError("SETLIST: constant at K[B] must be a number.", frame.Function, pc);

									int valueBase = inst.C;
									int count = frame.RegisterTop - valueBase;
									if (count < 0)
										count = 0;

									for (int i = 0; i < count; i++)
									{
										tbl.Set(new LuaValue(startIndex + i), registers[valueBase + i]);
									}

									pc++;
									break;
								}

							case OpCode.GETGLOBAL:
								{
									var key = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var targetGlobals = frame.Globals ?? context.Globals;
									if (key.TryGetString(out var keyStr) && keyStr == "_ENV")
									{
										registers[inst.A] = targetGlobals;
									}
									else
									{
										var current = (LuaValue)targetGlobals;
										while (true)
										{
											if (current.TryGetTable(out var curTbl))
											{
												var raw = curTbl.Get(key);
												if (raw.Type != LuaType.Nil)
												{
													registers[inst.A] = raw;
													break;
												}
											}

											var index = GetMetamethod(context.State, current, LuaMetatableEvent.Index);
											if (index.Type == LuaType.Nil)
											{
												registers[inst.A] = LuaValue.Nil;
												break;
											}

											if (index.TryGetFunction(out var indexFunc))
											{
												LuaValue[] mmResult;
												if (async)
													mmResult = await indexFunc.InvokeAsync(context, new[] { current, key });
												else
													mmResult = indexFunc.Invoke(context, new[] { current, key });
												registers[inst.A] = mmResult.Length > 0 ? mmResult[0] : LuaValue.Nil;
												break;
											}

											if (index.TryGetTable(out var indexTable))
											{
												current = indexTable;
												continue;
											}

											registers[inst.A] = LuaValue.Nil;
											break;
										}
									}
									pc++;
									break;
								}

							case OpCode.SETGLOBAL:
								{
									var key = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var targetGlobals = frame.Globals ?? context.Globals;
									if (key.TryGetString(out var keyStr) && keyStr == "_ENV")
									{
										var newEnv = registers[inst.A];
										if (newEnv.TryGetTable(out var envTable))
										{
											if (frame.Globals is not null)
												frame.Globals = envTable;
											else
												context.Globals = envTable;
										}
									}
									else
									{
										var assignedValue = registers[inst.A];
										if (targetGlobals.ContainsKey(key))
										{
											targetGlobals.Set(key, assignedValue);
										}
										else
										{
											var newIndex = GetMetamethod(context.State, targetGlobals, LuaMetatableEvent.NewIndex);
											if (newIndex.TryGetFunction(out var newIndexFunc))
											{
												if (async)
													await newIndexFunc.InvokeAsync(context, new[] { (LuaValue)targetGlobals, key, assignedValue });
												else
													newIndexFunc.Invoke(context, new[] { (LuaValue)targetGlobals, key, assignedValue });
											}
											else
											{
												targetGlobals.Set(key, assignedValue);
											}
										}
									}
									pc++;
									break;
								}

							case OpCode.LOCK:
								{
									var lockTarget = registers[inst.A];
									if (async)
										await LuaMonitor.EnterAsync(lockTarget);
									else
										LuaMonitor.Enter(lockTarget);
									lockedObjects.Push(lockTarget);
									pc++;
									break;
								}

							case OpCode.UNLOCK:
								{
									var lockTarget = registers[inst.A];
									LuaMonitor.Exit(lockTarget);
									// Remove from tracking stack (search from top).
									if (lockedObjects.Count > 0 && lockedObjects.Peek() is LuaValue locked && locked == lockTarget)
										lockedObjects.Pop();
									pc++;
									break;
								}

							case OpCode.CLOSURE:
								{
									var innerProtos = frame.Function.InnerPrototypes;
									if (inst.B >= innerProtos.Length)
										throw RuntimeError("CLOSURE: inner prototype index out of range.", frame.Function, pc);
									var proto = innerProtos[inst.B];

									var upvalueDescs = proto.UpvalueDescriptions;
									var upvalues = new Upvalue[upvalueDescs.Length];

									for (int i = 0; i < upvalueDescs.Length; i++)
									{
										var desc = upvalueDescs[i];
										if (desc.IsLocal)
										{
											// Capture from the current frame.
											var existing = frame.OpenUpvalues?[desc.RegisterIndex];
											if (existing != null)
											{
												upvalues[i] = existing;
											}
											else
											{
												var upval = new Upvalue(registers, desc.RegisterIndex);
												if (frame.OpenUpvalues == null)
													frame.OpenUpvalues = new Upvalue[registers.Length];
												frame.OpenUpvalues[desc.RegisterIndex] = upval;
												upvalues[i] = upval;
											}
										}
										else
										{
											// Capture from an outer scope: reuse from the current closure's upvalues.
											var closure = frame.Closure
												?? throw RuntimeError("CLOSURE: non-local upvalue requires an enclosing closure.", frame.Function, pc);
											upvalues[i] = closure.Upvalues[desc.RegisterIndex];
										}
									}

									registers[inst.A] = new LuaNativeFunction(proto, upvalues);
									pc++;
									break;
								}

							case OpCode.GETUPVAL:
								{
									var closure = frame.Closure
										?? throw RuntimeError("GETUPVAL: no closure in current frame.", frame.Function, pc);
									if (inst.B >= closure.Upvalues.Length)
										throw RuntimeError("GETUPVAL: invalid upvalue index.", frame.Function, pc);
									registers[inst.A] = closure.Upvalues[inst.B].Value;
									pc++;
									break;
								}

							case OpCode.SETUPVAL:
								{
									var closure = frame.Closure
										?? throw RuntimeError("SETUPVAL: no closure in current frame.", frame.Function, pc);
									if (inst.A >= closure.Upvalues.Length)
										throw RuntimeError("SETUPVAL: invalid upvalue index.", frame.Function, pc);
									closure.Upvalues[inst.A].Value = registers[inst.B];
									pc++;
									break;
								}

							case OpCode.CLOSE:
								{
									int startReg = inst.A;
									if (frame.OpenUpvalues != null)
									{
										for (int i = startReg; i < frame.OpenUpvalues.Length; i++)
										{
											var uv = frame.OpenUpvalues[i];
											if (uv != null)
											{
												uv.Close();
												frame.OpenUpvalues[i] = null;
											}
										}
									}
									pc++;
									break;
								}

							case OpCode.AWAIT:
								{
									if (!async)
										throw RuntimeError("Awaiting is only supported in asyncronous contexts.", frame.Function, pc);


									LuaValue[] results;
									var awaitable = registers[inst.A];

									var awaitMm = GetMetamethod(context.State, awaitable, LuaMetatableEvent.Await);
									if (awaitMm.TryGetFunction(out var awaitFunction))
									{
										try
										{
											results = await AwaitWithCancellation(
												awaitFunction.InvokeAsync(context, awaitable), context.CancellationToken);
										}
										catch (OperationCanceledException)
										{
											// Cancellation is the host's decision: it aborts the script instead of
											// becoming a Lua error that try/catch or pcall could swallow.
											throw;
										}
										catch (LuaRuntimeException)
										{
											throw; // Already a LuaRuntimeException — let it propagate to TRY handlers.
										}
										catch (Exception ex)
										{
											// Wrap non-Lua exceptions (e.g. from faulted tasks) so Lua try/catch can handle them.
											throw RuntimeError(ex.Message, frame.Function, pc, ex);
										}
									}
									else
									{
										if (!awaitable.TryGetTask(out var awaitedTask))
											throw RuntimeError("Cannot await a non-LuaTask or a value that does not have an __await metamethod.", frame.Function, pc);

										try
										{
											// A task that is already finished (or a run nobody can cancel) is awaited
											// exactly as before: only a genuinely pending, cancellable wait is raced.
											results = await AwaitWithCancellation(awaitedTask, context.CancellationToken);
										}
										catch (OperationCanceledException)
										{
											// Cancellation is the host's decision: it aborts the script instead of
											// becoming a Lua error that try/catch or pcall could swallow.
											throw;
										}
										catch (LuaRuntimeException)
										{
											throw; // Already a LuaRuntimeException — let it propagate to TRY handlers.
										}
										catch (Exception ex)
										{
											// Wrap non-Lua exceptions (e.g. from faulted tasks) so Lua try/catch can handle them.
											throw RuntimeError(ex.Message, frame.Function, pc, ex);
										}
									}

									// C = 0 means "accept all results" (Lua multiple-return convention).
									int wantResults = inst.C == 0 ? results.Length : inst.C;
									int storeCount = Math.Min(results.Length, wantResults);
									// Bound writes to available register space.
									int maxWrite = registers.Length - inst.A;
									if (storeCount > maxWrite)
										storeCount = maxWrite;
									if (wantResults > maxWrite)
										wantResults = maxWrite;
									for (int i = 0; i < storeCount; i++)
										registers[inst.A + i] = results[i];
									// Pad with nil if fewer results than expected.
									for (int i = storeCount; i < wantResults; i++)
										registers[inst.A + i] = LuaValue.Nil;

									// If zero results and C=0 ("accept all"), write nil into R[A]
									// so that subsequent code / RETURN B=0 sees a clean value.
									if (storeCount == 0 && results.Length == 0 && inst.C == 0)
									{
										registers[inst.A] = LuaValue.Nil;
										storeCount = 1;
									}

									// Publish the exact top of the produced values for multret consumers
									// (SETLIST / RETURN with B=0). Only an expanding producer (C=0) is
									// ever consumed that way, and the top must be exact rather than a
									// high-water mark: nested producers inside the awaited expression
									// would otherwise leave a stale top and leak their registers into
									// the result.
									if (inst.C == 0)
										frame.RegisterTop = inst.A + storeCount;

									pc++;
									break;
								}

							case OpCode.MOVE:
								{
									registers[inst.A] = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									pc++;
									break;
								}

							case OpCode.ADD:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									if (lhs.Type == LuaType.Number && rhs.Type == LuaType.Number)
									{
										registers[inst.A] = new LuaValue(lhs.AsNumberUnsafe() + rhs.AsNumberUnsafe());
										pc++;
										break;
									}
									var mmResult = TryBinaryMetamethod(lhs, rhs, LuaMetatableEvent.Add, context);
									registers[inst.A] = mmResult ?? ArithOp(lhs, rhs, ArithOpKind.Add, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.SUB:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									if (lhs.Type == LuaType.Number && rhs.Type == LuaType.Number)
									{
										registers[inst.A] = new LuaValue(lhs.AsNumberUnsafe() - rhs.AsNumberUnsafe());
										pc++;
										break;
									}
									var mmResult = TryBinaryMetamethod(lhs, rhs, LuaMetatableEvent.Sub, context);
									registers[inst.A] = mmResult ?? ArithOp(lhs, rhs, ArithOpKind.Sub, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.MUL:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									if (lhs.Type == LuaType.Number && rhs.Type == LuaType.Number)
									{
										registers[inst.A] = new LuaValue(lhs.AsNumberUnsafe() * rhs.AsNumberUnsafe());
										pc++;
										break;
									}
									var mmResult = TryBinaryMetamethod(lhs, rhs, LuaMetatableEvent.Mul, context);
									registers[inst.A] = mmResult ?? ArithOp(lhs, rhs, ArithOpKind.Mul, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.DIV:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									if (lhs.Type == LuaType.Number && rhs.Type == LuaType.Number)
									{
										registers[inst.A] = new LuaValue(lhs.AsNumberUnsafe() / rhs.AsNumberUnsafe());
										pc++;
										break;
									}
									var mmResult = TryBinaryMetamethod(lhs, rhs, LuaMetatableEvent.Div, context);
									registers[inst.A] = mmResult ?? ArithOp(lhs, rhs, ArithOpKind.Div, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.IDIV:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									if (lhs.Type == LuaType.Number && rhs.Type == LuaType.Number)
									{
										registers[inst.A] = new LuaValue(Math.Floor(lhs.AsNumberUnsafe() / rhs.AsNumberUnsafe()));
										pc++;
										break;
									}
									var mmResult = TryBinaryMetamethod(lhs, rhs, LuaMetatableEvent.IDiv, context);
									registers[inst.A] = mmResult ?? ArithOp(lhs, rhs, ArithOpKind.IDiv, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.EQ:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									var mmResult = TryComparisonMetamethod(lhs, rhs, LuaMetatableEvent.Eq, context);
									registers[inst.A] = mmResult.HasValue
										? LuaValue.FromBoolean(mmResult.Value)
										: CompareOp(lhs, rhs, CompareOpKind.Eq, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.LT:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									// Try __lt first, then fall back to __le on swapped operands (Lua 5.3 semantics).
									var mmResult = TryComparisonMetamethod(lhs, rhs, LuaMetatableEvent.Lt, context);
									if (mmResult.HasValue)
									{
										registers[inst.A] = LuaValue.FromBoolean(mmResult.Value);
									}
									else
									{
										var mmLeSwapped = TryComparisonMetamethod(rhs, lhs, LuaMetatableEvent.Le, context);
										registers[inst.A] = mmLeSwapped.HasValue
											? LuaValue.FromBoolean(!mmLeSwapped.Value)
											: CompareOp(lhs, rhs, CompareOpKind.Lt, inst, frame, pc);
									}
									pc++;
									break;
								}

							case OpCode.LE:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									// Try __le first, then fall back to __lt on swapped operands (Lua 5.3 semantics).
									var mmResult = TryComparisonMetamethod(lhs, rhs, LuaMetatableEvent.Le, context);
									if (mmResult.HasValue)
									{
										registers[inst.A] = LuaValue.FromBoolean(mmResult.Value);
									}
									else
									{
										var mmLtSwapped = TryComparisonMetamethod(rhs, lhs, LuaMetatableEvent.Lt, context);
										registers[inst.A] = mmLtSwapped.HasValue
											? LuaValue.FromBoolean(!mmLtSwapped.Value)
											: CompareOp(lhs, rhs, CompareOpKind.Le, inst, frame, pc);
									}
									pc++;
									break;
								}

							case OpCode.GT:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									// GT: try __lt on swapped operands (b < a), then fallback.
									var mmResult = TryComparisonMetamethod(rhs, lhs, LuaMetatableEvent.Lt, context);
									if (mmResult.HasValue)
									{
										registers[inst.A] = LuaValue.FromBoolean(mmResult.Value);
									}
									else
									{
										var mmLe = TryComparisonMetamethod(lhs, rhs, LuaMetatableEvent.Le, context);
										registers[inst.A] = mmLe.HasValue
											? LuaValue.FromBoolean(!mmLe.Value)
											: CompareOp(lhs, rhs, CompareOpKind.Gt, inst, frame, pc);
									}
									pc++;
									break;
								}

							case OpCode.GE:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									// GE: try __le on swapped operands (b <= a), then fallback.
									var mmResult = TryComparisonMetamethod(rhs, lhs, LuaMetatableEvent.Le, context);
									if (mmResult.HasValue)
									{
										registers[inst.A] = LuaValue.FromBoolean(mmResult.Value);
									}
									else
									{
										var mmLt = TryComparisonMetamethod(lhs, rhs, LuaMetatableEvent.Lt, context);
										registers[inst.A] = mmLt.HasValue
											? LuaValue.FromBoolean(!mmLt.Value)
											: CompareOp(lhs, rhs, CompareOpKind.Ge, inst, frame, pc);
									}
									pc++;
									break;
								}

							case OpCode.POW:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									if (lhs.Type == LuaType.Number && rhs.Type == LuaType.Number)
									{
										registers[inst.A] = new LuaValue(Math.Pow(lhs.AsNumberUnsafe(), rhs.AsNumberUnsafe()));
										pc++;
										break;
									}
									var mmResult = TryBinaryMetamethod(lhs, rhs, LuaMetatableEvent.Pow, context);
									registers[inst.A] = mmResult ?? ArithOp(lhs, rhs, ArithOpKind.Pow, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.MOD:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									if (lhs.Type == LuaType.Number && rhs.Type == LuaType.Number)
									{
										var ma = lhs.AsNumberUnsafe();
										var mb = rhs.AsNumberUnsafe();
										if (mb == 0)
											throw RuntimeError("Cannot perform modulo with zero divisor.", frame.Function, pc);
										registers[inst.A] = new LuaValue(ma - Math.Floor(ma / mb) * mb);
										pc++;
										break;
									}
									var mmResult = TryBinaryMetamethod(lhs, rhs, LuaMetatableEvent.Mod, context);
									registers[inst.A] = mmResult ?? ArithOp(lhs, rhs, ArithOpKind.Mod, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.CONCAT:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									var result = TryBinaryMetamethod(lhs, rhs, LuaMetatableEvent.Concat, context);
									if (result == null)
									{
										// In Lua, only strings and numbers can be concatenated;
										// numbers are converted to strings automatically.
										if (lhs.Type != LuaType.String && lhs.Type != LuaType.Number)
											throw RuntimeError($"Cannot concatenate '{lhs.TypeName}' with '{rhs.TypeName}'.", frame.Function, pc);
										if (rhs.Type != LuaType.String && rhs.Type != LuaType.Number)
											throw RuntimeError($"Cannot concatenate '{lhs.TypeName}' with '{rhs.TypeName}'.", frame.Function, pc);

										lhs.TryToString(out var sa);
										rhs.TryToString(out var sb);
										result = new LuaValue(sa + sb);
									}
									registers[inst.A] = result!.Value;
									pc++;
									break;
								}

							case OpCode.UNM:
								{
									var operand = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									if (operand.Type == LuaType.Number)
									{
										registers[inst.A] = new LuaValue(-operand.AsNumberUnsafe());
										pc++;
										break;
									}
									var result = TryUnaryMetamethod(operand, LuaMetatableEvent.Unm, context);
									if (result == null)
									{
										if (!operand.TryToNumber(out var value))
											throw RuntimeError($"Cannot perform arithmetic (unary minus) on a '{operand.TypeName}' value (must have __unm metamethod or be a number).", frame.Function, pc);
										result = new LuaValue(-value);
									}
									registers[inst.A] = result!.Value;
									pc++;
									break;
								}

							case OpCode.NOT:
								{
									registers[inst.A] = LuaValue.FromBoolean(
										!GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc).ToBoolean());
									pc++;
									break;
								}

							case OpCode.LEN:
								{
									var operand = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var result = TryUnaryMetamethod(operand, LuaMetatableEvent.Len, context);
									if (result == null)
									{
										switch (operand.Type)
										{
											case LuaType.String:
												operand.TryToString(out var s);
												result = new LuaValue(s!.Length);
												break;
											case LuaType.Table:
												var table = operand.AsTable();
												result = new LuaValue(table.Length);
												break;
											default:
												throw RuntimeError($"Cannot get length of a '{operand.TypeName}' value (must have __len metamethod or be a string or table).", frame.Function, pc);
										}
									}
									registers[inst.A] = result!.Value;
									pc++;
									break;
								}

							case OpCode.NE:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									// NE: try __eq metamethod, then negate.
									var mmResult = TryComparisonMetamethod(lhs, rhs, LuaMetatableEvent.Eq, context);
									if (mmResult.HasValue)
										registers[inst.A] = LuaValue.FromBoolean(!mmResult.Value);
									else
										registers[inst.A] = CompareOp(lhs, rhs, CompareOpKind.Ne, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.BAND:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									var mmResult = TryBinaryMetamethod(lhs, rhs, LuaMetatableEvent.BAnd, context);
									registers[inst.A] = mmResult ?? BitwiseOp(lhs, rhs, BitwiseOpKind.And, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.BOR:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									var mmResult = TryBinaryMetamethod(lhs, rhs, LuaMetatableEvent.BOr, context);
									registers[inst.A] = mmResult ?? BitwiseOp(lhs, rhs, BitwiseOpKind.Or, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.BXOR:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									var mmResult = TryBinaryMetamethod(lhs, rhs, LuaMetatableEvent.BXor, context);
									registers[inst.A] = mmResult ?? BitwiseOp(lhs, rhs, BitwiseOpKind.Xor, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.SHL:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									var mmResult = TryBinaryMetamethod(lhs, rhs, LuaMetatableEvent.ShL, context);
									registers[inst.A] = mmResult ?? BitwiseOp(lhs, rhs, BitwiseOpKind.Shl, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.SHR:
								{
									var lhs = GetRK(registers, constants, inst.B, inst.Flags.HasFlag(OpFlags.KB), frame, pc);
									var rhs = GetRK(registers, constants, inst.C, inst.Flags.HasFlag(OpFlags.KC), frame, pc);
									var mmResult = TryBinaryMetamethod(lhs, rhs, LuaMetatableEvent.ShR, context);
									registers[inst.A] = mmResult ?? BitwiseOp(lhs, rhs, BitwiseOpKind.Shr, inst, frame, pc);
									pc++;
									break;
								}

							case OpCode.TRY:
								{
									int catchReg = inst.A; // 0xFF = none
									int catchPC = pc + 1 + GetSignedOffset(inst);
									tryHandlers.Push(new TryHandlerInfo
									{
										CatchPC = catchPC,
										CatchVarReg = catchReg != 0xFF ? catchReg : null,
										Used = false
									});
									pc++;
									break;
								}

							case OpCode.ENDTRY:
								{
									if (tryHandlers.Count > 0)
										tryHandlers.Pop();
									pc++;
									break;
								}

							case OpCode.THROW:
								{
									// `throw` raises the value itself, so try/catch can bind a table or a number
									// instead of a lossy string rendering of it.
									throw RuntimeError(registers[inst.A], frame.Function, pc);
								}

							case OpCode.CALL:
								{
									var func = registers[inst.A];
									pc++;

									int wantResults = inst.C;

									// Collect arguments.
									LuaValue[] args;
									bool hasVarArgCall = inst.Flags.HasFlag(OpFlags.VarArgCall);
									if (hasVarArgCall)
									{
										// Last argument is vararg: read fixed args from registers,
										// then append varargs from the current frame.
										var frameVarArgs = frame.VarArgs ?? Array.Empty<LuaValue>();
										// inst.B includes 1 for the vararg placeholder.
										int fixedCount = inst.B - 1;
										args = new LuaValue[fixedCount + frameVarArgs.Length];
										for (int i = 0; i < fixedCount; i++)
											args[i] = registers[inst.A + 1 + i];
										for (int i = 0; i < frameVarArgs.Length; i++)
											args[fixedCount + i] = frameVarArgs[i];
									}
									else if (inst.Flags.HasFlag(OpFlags.ExpandArgs))
									{
										// The trailing argument produced a variable number of values: the
										// arguments run from R[A+1] up to the register top that its CALL/AWAIT
										// published. Nothing is read beyond that top, so a producer that yields
										// no values at all leaves exactly inst.B arguments behind (its own
										// slot included, which is the empty trailing position).
										int expandBase = inst.A + 1;
										int total = frame.RegisterTop - expandBase;
										if (total < 0)
											total = 0;
										int limit = registers.Length - expandBase;
										if (total > limit)
											total = limit;
										args = new LuaValue[total];
										for (int i = 0; i < total; i++)
											args[i] = registers[expandBase + i];
									}
									else
									{
										args = new LuaValue[inst.B];
										for (int i = 0; i < inst.B; i++)
											args[i] = registers[inst.A + 1 + i];
									}
									int argCount = args.Length;

									// ── Direct function call (bytecode or callback) ──
									if (func.TryGetFunction(out var luaFunc))
									{
										// ── Async function: launch and return a LuaTask immediately ──
										if (luaFunc.IsAsync)
										{
											try
											{
												var csharpTask = luaFunc.InvokeAsync(context, args);
												registers[inst.A] = csharpTask;
												// Clear the next register to prevent stale values (e.g. LuaThread
												// from a previous CALL argument) from leaking into subsequent
												// multi-return after AWAIT with fewer results.
												if (inst.A + 1 < registers.Length)
													registers[inst.A + 1] = LuaValue.Nil;
												// The call produces a single value (the LuaTask) at R[A].
												frame.RegisterTop = inst.A + 1;
											}
											catch (LuaRuntimeException ex) when (!ex.HasPosition && ex.AddPosition)
											{
												throw WithPosition(ex, function, pc - 1);
											}
											// pc already advanced; execution continues without blocking.
											break;
										}

										// ── Synchronous call (bytecode function or C# callback) ──
										if (luaFunc is LuaNativeFunction && depth >= maxStackSize)
											throw RuntimeError("Call stack overflow.", frame.Function, pc - 1);

										try
										{
											LuaValue[] results;
											if (luaFunc is LuaNativeFunction nativeFunc)
											{
												// Bytecode functions recurse on the C# stack instead of pushing a frame.
												results = await CallInternal(
													nativeFunc.Prototype, context, async, args, nativeFunc, depth + 1);
											}
											else if (async)
											{
												// ── C# callback function ──
												results = await luaFunc.InvokeAsync(context, args);
											}
											else
											{
												results = luaFunc.Invoke(context, args);
											}

											// Store results in R[A]..R[A + effectiveWant - 1].
											// C=0 means "accept all results" (Lua multiple-return convention).
											int effectiveWant = wantResults == 0 ? results.Length : wantResults;
											int storeCount = Math.Min(results.Length, effectiveWant);
											// Bound writes to available register space.
											int callMaxWrite = registers.Length - inst.A;
											if (storeCount > callMaxWrite)
												storeCount = callMaxWrite;
											if (effectiveWant > callMaxWrite)
												effectiveWant = callMaxWrite;
											for (int i = 0; i < storeCount; i++)
												registers[inst.A + i] = results[i];
											// Pad with nil if fewer results than expected.
											for (int i = storeCount; i < effectiveWant; i++)
												registers[inst.A + i] = LuaValue.Nil;

											// Publish the exact top for multret consumers, but only when the
											// caller asked for all results (C=0).
											if (inst.C == 0)
												frame.RegisterTop = inst.A + storeCount;
										}
										catch (LuaRuntimeException ex) when (!ex.HasPosition && ex.AddPosition)
										{
											throw WithPosition(ex, function, pc - 1);
										}
										break;
									}

									// ── Not a function — try __call metamethod ──
									var call = GetMetamethod(context.State, func, LuaMetatableEvent.Call);
									if (call.TryGetFunction(out var callFunc))
									{
										// Build arguments: metamethod receives (func, ...originalArgs).
										var callArgs = new LuaValue[1 + argCount];
										callArgs[0] = func;
										for (int i = 0; i < argCount; i++)
											callArgs[1 + i] = args[i];

										// An async metamethod is a call like any other: the caller receives
										// the task, not the value it will produce. Awaiting here would make
										// obj(...) silently resolve while f(...) returns a task, and the two
										// spellings of the same call would need different await rules.
										if (async && callFunc.IsAsync)
										{
											try
											{
												var csharpTask = callFunc.InvokeAsync(context, callArgs);
												registers[inst.A] = csharpTask;
												if (inst.A + 1 < registers.Length)
													registers[inst.A + 1] = LuaValue.Nil;
												// The call produces a single value (the LuaTask) at R[A].
												frame.RegisterTop = inst.A + 1;
											}
											catch (LuaRuntimeException ex) when (!ex.HasPosition && ex.AddPosition)
											{
												throw WithPosition(ex, function, pc - 1);
											}

											break;
										}

										LuaValue[] results;
										if (async)
											results = await callFunc.InvokeAsync(context, callArgs);
										else
											results = callFunc.Invoke(context, callArgs);

										// C=0 means "accept all results" (Lua multiple-return convention).
										int effectiveWant = wantResults == 0 ? results.Length : wantResults;
										int storeCount = Math.Min(results.Length, effectiveWant);
										// Bound writes to available register space.
										int mmMaxWrite = registers.Length - inst.A;
										if (storeCount > mmMaxWrite)
											storeCount = mmMaxWrite;
										if (effectiveWant > mmMaxWrite)
											effectiveWant = mmMaxWrite;
										for (int i = 0; i < storeCount; i++)
											registers[inst.A + i] = results[i];
										for (int i = storeCount; i < effectiveWant; i++)
											registers[inst.A + i] = LuaValue.Nil;

										// Publish the exact top for multret consumers, but only when the
										// caller asked for all results (C=0).
										if (inst.C == 0)
											frame.RegisterTop = inst.A + storeCount;
									}
									else
									{
										throw RuntimeError("Call target must be a function or have __call metamethod.", frame.Function, pc - 1);
									}

									break;
								}

							case OpCode.RETURN:
								{
									// B = 0 means "variable number of results" (Lua convention).
									// Return all values from R[A] to RegisterTop (tracked by AWAIT).
									int resultCount = inst.B == 0
										? Math.Max(0, frame.RegisterTop - inst.A)
										: inst.B;
									pc++;

									// Close all open upvalues in the current frame.
									if (frame.OpenUpvalues != null)
									{
										foreach (var uv in frame.OpenUpvalues)
											uv?.Close();
									}

									// The caller stores these values at the destination of its CALL.
									var results = new LuaValue[resultCount];
									for (int i = 0; i < resultCount; i++)
										results[i] = registers[inst.A + i];
									return results;
								}

							case OpCode.FORPREP:
								{
									// R[A] -= R[A+2]; pc += sBx
									var start = registers[inst.A];
									var step = registers[inst.A + 2];
									if (!start.TryToNumber(out var s) || !step.TryToNumber(out var st))
										throw RuntimeError("Operands in for loop must be numbers.", frame.Function, pc);

									registers[inst.A] = new LuaValue(s - st);
									pc += GetSignedOffset(inst);
									break;
								}

							case OpCode.FORLOOP:
								{
									// R[A] += R[A+2]; check condition; jump if true
									var counter = registers[inst.A];
									var limit = registers[inst.A + 1];
									var step = registers[inst.A + 2];

									if (!counter.TryToNumber(out var c) || !limit.TryToNumber(out var l) || !step.TryToNumber(out var st))
										throw RuntimeError("Operands in for loop must be numbers.", frame.Function, pc);

									c += st;
									registers[inst.A] = new LuaValue(c);

									bool cont;
									if (st > 0)
										cont = c <= l;
									else
										cont = c >= l;

									if (cont)
										pc += GetSignedOffset(inst);
									else
										pc++;
									break;
								}

								case OpCode.TFORCALL:
								{
									// Call R[A] (the iterator function) with arguments R[A+1] (state), R[A+2] (var).
									// Results are stored at R[A+3].. (for loop variables).
									// R[A+2] is updated from the first result (new var).
									// R[A+1] (state) is NOT updated — it remains as set by the initialiser
									// (e.g. pairs/ipairs), following standard Lua semantics.
									if (!registers[inst.A].TryGetFunction(out var tforFunc))
										throw RuntimeError("Operand in for-in loop must be a function.", frame.Function, pc);

									var tforArgs = new LuaValue[] { registers[inst.A + 1], registers[inst.A + 2] };

									LuaValue[] results;
									if (async)
										results = await tforFunc.InvokeAsync(context, tforArgs);
									else
										results = tforFunc.Invoke(context, tforArgs);

									// Store results at R[A+3].. (for loop variables mapped by the compiler).
									int baseResult = inst.A + 3;
									int wantResults = inst.C;
									if (wantResults == 0)
										wantResults = results.Length;

									for (int i = 0; i < wantResults && i < results.Length; i++)
										registers[baseResult + i] = results[i];
									for (int i = results.Length; i < wantResults; i++)
										registers[baseResult + i] = LuaValue.Nil;

									// Update var (R[A+2]) from the first result. Nil if exhausted.
									registers[inst.A + 2] = results.Length > 0 ? results[0] : LuaValue.Nil;

									pc++;
									break;
								}

							case OpCode.TFORLOOP:
								{
									// If R[A+2] (current value) != nil, jump to body;
									// otherwise fall through to the exit jump (emitted by the compiler).
									// R[A] (the iterator function) is preserved across iterations.
									if (registers[inst.A + 2].Type != LuaType.Nil)
									{
										pc += GetSignedOffset(inst);
									}
									else
									{
										pc++;
									}
									break;
								}

							case OpCode.VARARG:
								{
									var varArgs = frame.VarArgs ?? Array.Empty<LuaValue>();
									int want = inst.B;
									if (want == 0)
										want = varArgs.Length;

									// Bound to available register space.
									int maxWrite = registers.Length - inst.A;
									if (want > maxWrite)
										want = maxWrite;

									for (int i = 0; i < want; i++)
									{
										if (i < varArgs.Length)
											registers[inst.A + i] = varArgs[i];
										else
											registers[inst.A + i] = LuaValue.Nil;
									}

									// Publish the exact top for multret consumers, but only when the
									// expansion was requested (B=0).
									if (inst.B == 0)
										frame.RegisterTop = inst.A + want;

									pc++;
									break;
								}

							default:
								throw RuntimeError($"Unknown opcode: {inst.Code}.", frame.Function, pc);
						}
					}
					catch (LuaRuntimeException ex) when (tryHandlers.Count > 0)
					{
						// Find the nearest unused try handler (top of stack = innermost).
						// We must preserve the original order of handlers.
						TryHandlerInfo? found = null;
						var preserved = new List<TryHandlerInfo>();
						while (tryHandlers.Count > 0)
						{
							var h = tryHandlers.Pop();
							if (!h.Used && found is null)
							{
								h.Used = true;
								found = h;
							}
							preserved.Add(h);
						}
						// Push handlers back in reverse order (to restore original stack order).
						for (int i = preserved.Count - 1; i >= 0; i--)
							tryHandlers.Push(preserved[i]);

						if (found.HasValue)
						{
							var handler = found.Value;

							// A caught error keeps the value it was raised with: a table stays a table.
							if (handler.CatchVarReg.HasValue)
								registers[handler.CatchVarReg.Value] = ex.ErrorValue;
							pc = handler.CatchPC;
						}
						else
						{
							// rethrow — all handlers already used
							if (!ex.HasPosition && ex.AddPosition)
								throw WithPosition(ex, function, pc);
							throw;
						}
					}
					catch (LuaRuntimeException ex) when (!ex.HasPosition && ex.AddPosition)
					{
						throw WithPosition(ex, function, pc);
					}
				}
			}
			finally
			{
				// Release any remaining locks (in reverse order).
				// Only release locks owned by the current thread; after an await
				// we may have resumed on a different thread that doesn't own the lock.
				while (lockedObjects.Count > 0)
				{
					var obj = lockedObjects.Pop();
					LuaMonitor.Exit(obj);
				}
			}
		}

		// ── Error helpers ───────────────────────────────────────────────

		/// <summary>
		/// Creates a <see cref="LuaRuntimeException"/> with source position information
		/// from the current instruction pointer, if available.
		/// </summary>
		/// <param name="message">The error message.</param>
		/// <param name="function">The function prototype being executed.</param>
		/// <param name="pc">The current program counter (instruction index).</param>
		/// <returns>A new <see cref="LuaRuntimeException"/> with position information if available.</returns>
		private static LuaRuntimeException RuntimeError(string message, FunctionPrototype function, int pc)
		{
			var positions = function.Positions;
			if (positions != null && pc >= 0 && pc < positions.Length)
			{
				var pos = positions[pc];
				if (pos.IsValid)
					return new LuaRuntimeException(new LuaValue(message), pos);
			}
			return new LuaRuntimeException(message);
		}

		/// <summary>
		/// Creates a <see cref="LuaRuntimeException"/> with source position information
		/// from the current instruction pointer and an inner exception, if available.
		/// </summary>
		private static LuaRuntimeException RuntimeError(string message, FunctionPrototype function, int pc, Exception? inner)
		{
			var positions = function.Positions;
			if (positions != null && pc >= 0 && pc < positions.Length)
			{
				var pos = positions[pc];
				if (pos.IsValid)
					return new LuaRuntimeException(new LuaValue(message), pos, inner);
			}
			return new LuaRuntimeException(message, inner);
		}

		/// <summary>
		/// Creates a <see cref="LuaRuntimeException"/> carrying a Lua error value raised at the
		/// current instruction. The value itself is never rewritten: the position is appended to
		/// the CLR message and offered through <see cref="LuaRuntimeException.ErrorValueWithPosition"/>.
		/// </summary>
		private static LuaRuntimeException RuntimeError(LuaValue errorValue, FunctionPrototype function, int pc)
		{
			var positions = function.Positions;
			if (positions != null && pc >= 0 && pc < positions.Length)
			{
				var pos = positions[pc];
				if (pos.IsValid)
					return new LuaRuntimeException(errorValue, pos);
			}
			return new LuaRuntimeException(errorValue, addPosition: false);
		}

		/// <summary>
		/// Attaches the source position of the current instruction to an error that does not carry
		/// one yet, following Lua: a string error value gains the position, any other value travels
		/// untouched (which is why <c>error(msg, 0)</c> never reaches here at all).
		/// </summary>
		private static LuaRuntimeException WithPosition(LuaRuntimeException ex, FunctionPrototype function, int pc)
		{
			var positions = function.Positions;
			if (positions == null || pc < 0 || pc >= positions.Length)
				return ex;

			var pos = positions[pc];
			if (!pos.IsValid)
				return ex;

			// The value stays raw; the position is applied where the error is rendered for Lua.
			return new LuaRuntimeException(ex.ErrorValue, pos, ex.InnerException);
		}

		// ── Cancellation-aware awaiting ─────────────────────────────────

		/// <summary>
		/// Hands back the awaited task itself when there is nothing to observe - no cancellable token,
		/// or the task has already finished - so the common path keeps its original continuations.
		/// A pending, cancellable wait is raced against the token instead.
		/// </summary>
		private static Task<LuaValue[]> AwaitWithCancellation(Task<LuaValue[]> awaited, CancellationToken cancellationToken)
		{
			return !cancellationToken.CanBeCanceled || awaited.IsCompleted
				? awaited
				: RaceCancellation(awaited, cancellationToken);
		}

		/// <summary>
		/// Awaits a task until either it finishes or the token is cancelled, and fails with
		/// <see cref="OperationCanceledException"/> when the token wins, so a long await is
		/// interrupted instead of running to completion after the host gave up on the script.
		/// </summary>
		private static async Task<LuaValue[]> RaceCancellation(Task<LuaValue[]> awaited, CancellationToken cancellationToken)
		{
			var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			using (cancellationToken.Register(
				static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true), cancelled))
			{
				var finished = await Task.WhenAny(awaited, cancelled.Task).ConfigureAwait(false);
				if (finished == awaited)
					return await awaited.ConfigureAwait(false);

				// The abandoned operation keeps running in the background; its failure is observed
				// here so it is not reported as an unobserved task exception.
				_ = awaited.ContinueWith(
					static t => _ = t.Exception,
					CancellationToken.None,
					TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
					TaskScheduler.Default);
				throw new OperationCanceledException(cancellationToken);
			}
		}

		// ── Metamethod helpers ─────────────────────────────────────────

		/// <summary>
		/// Looks up a metamethod handler for the specified event on the given value.
		/// </summary>
		/// <param name="value">The value whose metatable to inspect.</param>
		/// <param name="evt">The metamethod event to look up.</param>
		/// <returns>
		/// The metamethod handler, or <see cref="LuaValue.Nil"/> if no suitable handler exists.
		/// </returns>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static LuaValue GetMetamethod(LuaState state, LuaValue value, LuaValue evt)
		{
			// 1. Check the individual metatable (per-object).
			var mt = value.TryGetObject(out var obj) ? obj.Metatable : null;
			if (mt != null && mt.TryGetValue(evt, out var mtVal))
				return mtVal;

			// 2. Fall back to the type-level metatable (shared for the Lua type).
			// A task source shares the metatable of the task type.
			var lookupType = value.Type == LuaType.TaskSource ? LuaType.Task : value.Type;
			var typeMt = state.TypeMetatables[(int)lookupType];
			if (typeMt is not null && typeMt.TryGetValue(evt, out var typeMtVal))
				return typeMtVal;

			return LuaValue.Nil;
		}

		/// <summary>
		/// Detaches the per-object metatable of a value for the duration of a metamethod call
		/// and returns the detached metatable, so the caller can restore it. Scalars own no metatable.
		/// </summary>
		private static LuaTable? StripMetatable(LuaValue value)
		{
			if (!value.TryGetObject(out var obj))
				return null;
			var saved = obj.Metatable;
			obj.Metatable = null;
			return saved;
		}

		/// <summary>
		/// Restores a metatable detached by <see cref="StripMetatable"/>.
		/// </summary>
		private static void RestoreMetatable(LuaValue value, LuaTable? saved)
		{
			if (value.TryGetObject(out var obj))
				obj.Metatable = saved;
		}

		/// <summary>
		/// Attempts to invoke a binary metamethod synchronously.
		/// </summary>
		private static LuaValue? TryBinaryMetamethod(
			LuaValue lhs, LuaValue rhs, LuaValue evt,
			LuaCallingContext context)
		{
			// Try left operand first.
			var mmLhs = GetMetamethod(context.State, lhs, evt);
			if (mmLhs.TryGetFunction(out var funcLhs))
			{
				// Temporarily strip metatables to prevent infinite recursion
				// when the metamethod itself uses the same operator on the operands.
				var savedLhs = StripMetatable(lhs);
				var savedRhs = StripMetatable(rhs);
				try
				{
					var result = funcLhs.Invoke(context, new[] { lhs, rhs });
					return result.Length > 0 ? result[0] : LuaValue.Nil;
				}
				finally
				{
					RestoreMetatable(lhs, savedLhs);
					RestoreMetatable(rhs, savedRhs);
				}
			}

			// Then try right operand.
			var mmRhs = GetMetamethod(context.State, rhs, evt);
			if (mmRhs.TryGetFunction(out var funcRhs))
			{
				var savedLhs = StripMetatable(lhs);
				var savedRhs = StripMetatable(rhs);
				try
				{
					var result = funcRhs.Invoke(context, new[] { lhs, rhs });
					return result.Length > 0 ? result[0] : LuaValue.Nil;
				}
				finally
				{
					RestoreMetatable(lhs, savedLhs);
					RestoreMetatable(rhs, savedRhs);
				}
			}

			return null;
		}


		/// <summary>
		/// Attempts to invoke a unary metamethod synchronously.
		/// </summary>
		private static LuaValue? TryUnaryMetamethod(
			LuaValue operand, LuaValue evt,
			LuaCallingContext context)
		{
			var mm = GetMetamethod(context.State, operand, evt);
			if (mm.TryGetFunction(out var func))
			{
				// Temporarily strip metatable to prevent infinite recursion
				// when the metamethod itself uses the same operator on the operand.
				var saved = StripMetatable(operand);
				try
				{
					var result = func.Invoke(context, new[] { operand });
					return result.Length > 0 ? result[0] : LuaValue.Nil;
				}
				finally
				{
					RestoreMetatable(operand, saved);
				}
			}
			return null;
		}


		/// <summary>
		/// Attempts to invoke a comparison metamethod synchronously.
		/// </summary>
		private static bool? TryComparisonMetamethod(
			LuaValue lhs, LuaValue rhs, LuaValue evt,
			LuaCallingContext context)
		{
			// Helper to safely invoke a comparison metamethod, stripping metatables
			// to prevent infinite recursion.
			bool? InvokeSafely(LuaFunction func)
			{
				var savedLhs = StripMetatable(lhs);
				var savedRhs = StripMetatable(rhs);
				try
				{
					var result = func.Invoke(context, new[] { lhs, rhs });
					return result.Length > 0 && result[0].ToBoolean();
				}
				finally
				{
					RestoreMetatable(lhs, savedLhs);
					RestoreMetatable(rhs, savedRhs);
				}
			}

			// Only invoke if both operands share the same metamethod.
			var mmLhs = GetMetamethod(context.State, lhs, evt);
			var mmRhs = GetMetamethod(context.State, rhs, evt);
			if (mmLhs.Type != LuaType.Nil && mmLhs == mmRhs)
			{
				if (mmLhs.TryGetFunction(out var func))
					return InvokeSafely(func);
			}
			return null;
		}



		// ── Operand resolution ────────────────────────────────────────

		/// <summary>
		/// Resolves an operand: if <paramref name="isConstant"/> is <see langword="true"/>,
		/// reads from the constant pool; otherwise reads from the register file.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static LuaValue GetRK(in LuaValue[] registers, in LuaValue[] constants, in ushort value,
			in bool isConstant, in CallStackFrame frame, in int pc)
		{
			if (isConstant)
			{
				if (value >= constants.Length)
					throw RuntimeError($"GetRK: constant index {value} out of range (constants length={constants.Length})", frame.Function, pc);
				return constants[value];
			}
			else
			{
				if (value >= registers.Length)
					throw RuntimeError($"GetRK: register index {value} out of range (constants length={constants.Length})", frame.Function, pc);
				return registers[value];
			}
		}

		/// <summary>
		/// Extracts the signed jump offset from an instruction.
		/// If <see cref="OpFlags.SignedBX"/> is set, B is treated as a signed 16-bit value.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int GetSignedOffset(Instruction inst)
		{
			return inst.Flags.HasFlag(OpFlags.SignedBX)
				? unchecked((short)inst.B)
				: inst.B;
		}

		// ── Arithmetic ─────────────────────────────────────────────────

		private enum ArithOpKind { Add, Sub, Mul, Div, IDiv, Pow, Mod }

		private static LuaValue ArithOp(LuaValue lhs, LuaValue rhs, ArithOpKind kind, Instruction inst, CallStackFrame frame, int pc)
		{
			if (!lhs.TryToNumber(out var a) || !rhs.TryToNumber(out var b))
			{
				throw RuntimeError($"Cannot perform arithmetic on a non-number value.", frame.Function, pc);
			}

			double result = kind switch
			{
				ArithOpKind.Add => a + b,
				ArithOpKind.Sub => a - b,
				ArithOpKind.Mul => a * b,
				ArithOpKind.Div => a / b,
				ArithOpKind.IDiv => Math.Floor(a / b),
				ArithOpKind.Pow => Math.Pow(a, b),
				ArithOpKind.Mod => b != 0 ? a - Math.Floor(a / b) * b : throw RuntimeError("Cannot perform modulo with zero divisor.", frame.Function, pc - 1),
				_ => throw RuntimeError($"Unknown arithmetic operation: {kind}.", frame.Function, pc)
			};
			
			return new LuaValue(result);
		}

		// ── Comparisons ────────────────────────────────────────────────

		private enum CompareOpKind { Eq, Lt, Le, Gt, Ge, Ne }

		private static LuaValue CompareOp(in LuaValue lhs, in LuaValue rhs, in CompareOpKind kind,
			in Instruction inst, in CallStackFrame frame, in int pc)
		{
			switch (kind)
			{
				case CompareOpKind.Eq:
					// Lua equality: values of different types are never equal (except numbers and strings
					// that convert, but in standard Lua, "1" == 1 is false).
					if (lhs.Type != rhs.Type || !lhs.Equals(rhs))
						return LuaValue.False;
					return LuaValue.True;

				case CompareOpKind.Ne:

					if (lhs.Type == rhs.Type && lhs.Equals(rhs))
						return LuaValue.False;
					return LuaValue.True;

				case CompareOpKind.Lt:

					if (lhs.Type == LuaType.Number && rhs.Type == LuaType.Number)
					{
						lhs.TryToNumber(out var a);
						rhs.TryToNumber(out var b);
						return LuaValue.FromBoolean(a < b);
					}

					if (lhs.Type == LuaType.String && rhs.Type == LuaType.String)
					{
						lhs.TryToString(out var sa);
						rhs.TryToString(out var sb);
						return LuaValue.FromBoolean(string.CompareOrdinal(sa, sb) < 0);
					}

					throw RuntimeError($"Cannot compare '{lhs.TypeName}' with '{rhs.TypeName}' using '<'.", frame.Function, pc);

				case CompareOpKind.Le:

					if (lhs.Type == LuaType.Number && rhs.Type == LuaType.Number)
					{
						lhs.TryToNumber(out var a);
						rhs.TryToNumber(out var b);
						return LuaValue.FromBoolean(a <= b);
					}

					if (lhs.Type == LuaType.String && rhs.Type == LuaType.String)
					{
						lhs.TryToString(out var sa);
						rhs.TryToString(out var sb);
						return LuaValue.FromBoolean(string.CompareOrdinal(sa, sb) <= 0);
					}

					throw RuntimeError($"Cannot compare '{lhs.TypeName}' with '{rhs.TypeName}' using '<='.", frame.Function, pc);

				case CompareOpKind.Gt:

					if (lhs.Type == LuaType.Number && rhs.Type == LuaType.Number)
					{
						lhs.TryToNumber(out var a);
						rhs.TryToNumber(out var b);
						return LuaValue.FromBoolean(a > b);
					}

					if (lhs.Type == LuaType.String && rhs.Type == LuaType.String)
					{
						lhs.TryToString(out var sa);
						rhs.TryToString(out var sb);
						return LuaValue.FromBoolean(string.CompareOrdinal(sa, sb) > 0);
					}

					throw RuntimeError($"Cannot compare '{lhs.TypeName}' with '{rhs.TypeName}' using '>'.", frame.Function, pc);

				case CompareOpKind.Ge:

					if (lhs.Type == LuaType.Number && rhs.Type == LuaType.Number)
					{
						lhs.TryToNumber(out var a);
						rhs.TryToNumber(out var b);
						return LuaValue.FromBoolean(a >= b);
					}

					if (lhs.Type == LuaType.String && rhs.Type == LuaType.String)
					{
						lhs.TryToString(out var sa);
						rhs.TryToString(out var sb);
						return LuaValue.FromBoolean(string.CompareOrdinal(sa, sb) >= 0);
					}

					throw RuntimeError($"Cannot compare '{lhs.TypeName}' with '{rhs.TypeName}' using '>='.", frame.Function, pc);

				default:

					throw RuntimeError($"Unknown comparison operation: {kind}.", frame.Function, pc);
			}
		}

		// ── Bitwise operations (Lua 5.3+) ───────────────────────────────

		private enum BitwiseOpKind { And, Or, Xor, Shl, Shr }

		/// <summary>
		/// Performs a bitwise operation on two Lua values.
		/// Both operands must be convertible to integers (Lua 5.3+ semantics).
		/// </summary>
		private static LuaValue BitwiseOp(in LuaValue lhs, in LuaValue rhs, in BitwiseOpKind kind,
			in Instruction inst, in CallStackFrame frame, in int pc)
		{
			if (!TryToInteger(lhs, out var a) || !TryToInteger(rhs, out var b))
				throw RuntimeError($"Cannot perform bitwise operation on non-integer values.", frame.Function, pc);

			long result = kind switch
			{
				BitwiseOpKind.And => a & b,
				BitwiseOpKind.Or => a | b,
				BitwiseOpKind.Xor => a ^ b,
				BitwiseOpKind.Shl => a << (int)b,
				BitwiseOpKind.Shr => a >> (int)b,
				_ => throw RuntimeError($"Unknown bitwise operation: {kind}.", frame.Function, pc)
			};

			return new LuaValue(result);
		}

		/// <summary>
		/// Stores information about an active try-catch handler in the VM.
		/// </summary>
		private struct TryHandlerInfo
		{
			/// <summary>
			/// The program counter to jump to when the catch block is entered.
			/// </summary>
			public int CatchPC;

			/// <summary>
			/// The register index to store the exception message, or <see langword="null"/> if none.
			/// </summary>
			public int? CatchVarReg;

			/// <summary>
			/// Indicates whether this handler has already been used to catch an exception.
			/// Prevents re-entering the same catch block.
			/// </summary>
			public bool Used;
		}

		/// <summary>
		/// Attempts to convert a <see cref="LuaValue"/> to a 64-bit signed integer
		/// following Lua 5.3+ conversion rules (must be an exact integer value).
		/// </summary>
		private static bool TryToInteger(LuaValue value, out long result)
		{
			if (value.TryToNumber(out var d))
			{
				// Must be a finite, exact integer value.
				if (!double.IsInfinity(d) && d == Math.Floor(d) && d >= long.MinValue && d <= long.MaxValue)
				{
					result = (long)d;
					return true;
				}
			}
			result = 0;
			return false;
		}
	}
}
