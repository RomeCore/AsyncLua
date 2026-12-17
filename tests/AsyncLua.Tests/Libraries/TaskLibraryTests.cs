using AsyncLua.Values;

namespace AsyncLua.Tests.Libraries;

/// <summary>
/// Tests for the <c>task</c> library functions, including
/// <c>task.pararun</c> with tables and concurrency limits.
/// </summary>
public class TaskLibraryTests
{
    private static LuaState CreateState()
    {
        var state = new LuaState()
            .LoadDefaultLibraries();

        state.SetGlobal("assert", new LuaCallbackFunction(
            (ctx, args) =>
            {
                if (args.Length > 0 && !args[0].ToBoolean())
                {
                    var msg = args.Length > 1 ? args[1].ToString() : "assertion failed!";
                    throw new LuaRuntimeException(msg);
                }
                return args.Length > 0 ? args : [];
            }, "assert"));

        return state;
    }

    // ═════════════════════════════════════════════════════
    //  BASIC TABLE ITERATION
    // ═════════════════════════════════════════════════════

    [Fact]
    public async Task Pararun_WithTable_ReturnsMappedResults()
    {
        var state = CreateState();

        var result = await state.ExecuteAsync(@"
            local tbl = {a = 1, b = 2, c = 3}
            local results = await task.pararun(tbl, function(v, k)
                return k .. '=' .. tostring(v)
            end)
            return results
        ");

        var resultTable = result.FirstValue().Table();
        Assert.Equal("a=1", resultTable.Get("a").Str());
        Assert.Equal("b=2", resultTable.Get("b").Str());
        Assert.Equal("c=3", resultTable.Get("c").Str());
    }

    [Fact]
    public async Task Pararun_WithArray_ReturnsByIndex()
    {
        var state = CreateState();

        var result = await state.ExecuteAsync(@"
            local tbl = {10, 20, 30}
            local results = await task.pararun(tbl, function(v, k)
                return v * 2
            end)
            return results
        ");

        var resultTable = result.FirstValue().Table();
        Assert.Equal(20.0, resultTable.Get(1.0).Number());
        Assert.Equal(40.0, resultTable.Get(2.0).Number());
        Assert.Equal(60.0, resultTable.Get(3.0).Number());
    }

    // ═════════════════════════════════════════════════════
    //  ASYNC CALLBACKS
    // ═════════════════════════════════════════════════════

    [Fact]
    public async Task Pararun_WithAsyncCallback_RunsConcurrently()
    {
        var state = CreateState();

        var result = await state.ExecuteAsync(@"
            local tbl = {1, 2, 3, 4, 5}
            local results = await task.pararun(tbl, async function(v, k)
                await task.delay(5)
                return v * 2
            end)
            return results
        ");

        var resultTable = result.FirstValue().Table();
        Assert.Equal(5, resultTable.Length);
        Assert.Equal(2.0, resultTable.Get(1.0).Number());
        Assert.Equal(4.0, resultTable.Get(2.0).Number());
        Assert.Equal(6.0, resultTable.Get(3.0).Number());
        Assert.Equal(8.0, resultTable.Get(4.0).Number());
        Assert.Equal(10.0, resultTable.Get(5.0).Number());
    }

    // ═════════════════════════════════════════════════════
    //  EDGE CASES
    // ═════════════════════════════════════════════════════

    [Fact]
    public async Task Pararun_WithEmptyTable_ReturnsEmptyTable()
    {
        var state = CreateState();

        var result = await state.ExecuteAsync(@"
            local results = await task.pararun({}, function(v, k)
                return v
            end)
            return results
        ");

        var resultTable = result.FirstValue().Table();
        Assert.Empty(resultTable);
    }

    [Fact]
    public async Task Pararun_CallbackReceivesKeyAndValue()
    {
        var state = CreateState();

        var result = await state.ExecuteAsync(@"
            local tbl = {10, 20, 30}
            local results = await task.pararun(tbl, function(v, k)
                return {key = k, value = v}
            end)
            return results
        ");

        var resultTable = result.FirstValue().Table();

        var item1 = resultTable.Get(1.0).Table();
        Assert.Equal(1.0, item1.Get("key").Number());
        Assert.Equal(10.0, item1.Get("value").Number());

        var item2 = resultTable.Get(2.0).Table();
        Assert.Equal(2.0, item2.Get("key").Number());
        Assert.Equal(20.0, item2.Get("value").Number());
    }

    [Fact]
    public async Task Pararun_ThrowsWhenFirstArgNotTable()
    {
        var state = CreateState();

        var ex = await Assert.ThrowsAsync<LuaRuntimeException>(() =>
            state.ExecuteAsync(@"
                local ok, err = pcall(task.pararun, 42, function(v, k) return v end)
                if not ok then error(err) end
                return nil
            "));

        Assert.Contains("pararun", ex.OriginalMessage);
    }

    [Fact]
    public async Task Pararun_ThrowsWhenNoCallback()
    {
        var state = CreateState();

        var ex = await Assert.ThrowsAsync<LuaRuntimeException>(() =>
            state.ExecuteAsync(@"
                local ok, err = pcall(task.pararun, {1, 2}, 42)
                if not ok then error(err) end
                return nil
            "));

        Assert.Contains("pararun", ex.OriginalMessage);
    }

    [Fact]
    public async Task Pararun_ThrowsWhenNotEnoughArgs()
    {
        var state = CreateState();

        var ex = await Assert.ThrowsAsync<LuaRuntimeException>(() =>
            state.ExecuteAsync(@"
                local ok, err = pcall(task.pararun, {1, 2})
                if not ok then error(err) end
                return nil
            "));

        Assert.Contains("pararun", ex.OriginalMessage);
    }

    [Fact]
    public async Task Pararun_ThrowsWhenConcurrencyLimitInvalid()
    {
        var state = CreateState();

        var ex = await Assert.ThrowsAsync<LuaRuntimeException>(() =>
            state.ExecuteAsync(@"
                local ok, err = pcall(task.pararun, {1, 2}, function(v, k) return v end, 0)
                if not ok then error(err) end
                return nil
            "));

        Assert.Contains("pararun", ex.OriginalMessage);
    }

    // ═════════════════════════════════════════════════════
    //  MULTIPLE RETURN VALUES
    // ═════════════════════════════════════════════════════

    [Fact]
    public async Task Pararun_MultipleReturnValues_WrappedInTuple()
    {
        var state = CreateState();

        var result = await state.ExecuteAsync(@"
            local tbl = {1, 2}
            local results = await task.pararun(tbl, function(v, k)
                return v, k, v * 10
            end)
            return results
        ");

        var resultTable = result.FirstValue().Table();

        var item1 = resultTable.Get(1.0).Table();
        Assert.Equal(3, item1.Length);
        Assert.Equal(1.0, item1.Get(1.0).Number());
        Assert.Equal(1.0, item1.Get(2.0).Number());
        Assert.Equal(10.0, item1.Get(3.0).Number());

        var item2 = resultTable.Get(2.0).Table();
        Assert.Equal(2.0, item2.Get(1.0).Number());
        Assert.Equal(2.0, item2.Get(2.0).Number());
        Assert.Equal(20.0, item2.Get(3.0).Number());
    }

    // ═════════════════════════════════════════════════════
    //  COMPOSITION
    // ═════════════════════════════════════════════════════

    [Fact]
    public async Task Pararun_WithNamedAsyncFunction_Works()
    {
        var state = CreateState();

        var result = await state.ExecuteAsync(@"
            local async function processItem(item)
                await task.delay(5)
                return item * 2
            end

            local tbl = {1, 2, 3}
            local results = await task.pararun(tbl, processItem)
            return results
        ");

        var resultTable = result.FirstValue().Table();
        Assert.Equal(3, resultTable.Length);
        Assert.Equal(2.0, resultTable.Get(1.0).Number());
        Assert.Equal(4.0, resultTable.Get(2.0).Number());
        Assert.Equal(6.0, resultTable.Get(3.0).Number());
    }

    [Fact]
    public async Task Pararun_NestedPararun_Works()
    {
        var state = CreateState();

        var result = await state.ExecuteAsync(@"
            local groups = {
                {1, 2},
                {3, 4},
                {5, 6}
            }
            local results = await task.pararun(groups, async function(group, idx)
                local doubled = await task.pararun(group, function(v, k)
                    return v * 2
                end)
                return doubled
            end)
            return results
        ");

        var resultTable = result.FirstValue().Table();

        var group1 = resultTable.Get(1.0).Table();
        Assert.Equal(2.0, group1.Get(1.0).Number());
        Assert.Equal(4.0, group1.Get(2.0).Number());

        var group2 = resultTable.Get(2.0).Table();
        Assert.Equal(6.0, group2.Get(1.0).Number());
        Assert.Equal(8.0, group2.Get(2.0).Number());

        var group3 = resultTable.Get(3.0).Table();
        Assert.Equal(10.0, group3.Get(1.0).Number());
        Assert.Equal(12.0, group3.Get(2.0).Number());
    }

    // ══════════════════════════════════
    //  task.create (TaskCompletionSource-like handle)
    // ══════════════════════════════════

    [Fact]
    public async Task Create_SetResultThenAwait_ReturnsMultipleValues()
    {
        var state = CreateState();

        var result = await state.ExecuteAsync(@"
            local t = task.create()
            task.set_result(t, 1, 2, 3)
            local a, b, c = await t
            return a, b, c
        ");

        Assert.Equal(3, result.Length);
        Assert.Equal(1.0, result[0].Number());
        Assert.Equal(2.0, result[1].Number());
        Assert.Equal(3.0, result[2].Number());
    }

    [Fact]
    public async Task Create_ColonSyntax_CompletesTheTask()
    {
        var state = CreateState();

        var result = await state.ExecuteAsync(@"
            local t = task.create()
            t:set_result(7, 8)
            local a, b = await t
            return a, b
        ");

        Assert.Equal(2, result.Length);
        Assert.Equal(7.0, result[0].Number());
        Assert.Equal(8.0, result[1].Number());
    }

    [Fact]
    public async Task Create_SetResultWithoutValues_AwaitsNil()
    {
        var state = CreateState();

        var result = await state.ExecuteAsync(@"
            local t = task.create()
            task.set_result(t)
            local a = await t
            return a == nil
        ");

        Assert.True(result.FirstValue().Bool());
    }

    [Fact]
    public async Task Create_SetErrorThenAwait_PropagatesError()
    {
        var state = CreateState();

        var ex = await Assert.ThrowsAsync<LuaRuntimeException>(() =>
            state.ExecuteAsync(@"
                local t = task.create()
                task.set_error(t, 'boom')
                await t
            "));

        Assert.Contains("boom", ex.OriginalMessage);
    }

    [Fact]
    public async Task Create_DefaultErrorMessage_WhenNoneGiven()
    {
        var state = CreateState();

        var ex = await Assert.ThrowsAsync<LuaRuntimeException>(() =>
            state.ExecuteAsync(@"
                local t = task.create()
                task.set_error(t)
                await t
            "));

        Assert.Contains("Task failed", ex.OriginalMessage);
    }

    [Fact]
    public async Task Create_PendingTask_CompletedFromHost_CanBeAwaited()
    {
        var state = CreateState();

        TaskCompletionSource<LuaValue[]>? captured = null;
        state.SetGlobal("capture_task", new LuaCallbackFunction(
            (ctx, args) =>
            {
                Assert.Equal(LuaType.TaskSource, args[0].Type);
                captured = args[0].AsTaskSource();
                return [];
            }, "capture_task"));

        await state.ExecuteAsync(@"
            local t = task.create()
            capture_task(t)
        ");

        Assert.NotNull(captured);
        Assert.Equal(TaskStatus.WaitingForActivation, captured!.Task.Status);

        // Complete the task from the host, then await it from Lua.
        captured.TrySetResult([new LuaValue(7), new LuaValue("hello")]);
        state.SetGlobal("resume_task", LuaValue.FromTaskSource(captured));

        var result = await state.ExecuteAsync(@"
            local a, b = await resume_task
            return a, b
        ");

        Assert.Equal(2, result.Length);
        Assert.Equal(7.0, result[0].Number());
        Assert.Equal("hello", result[1].Str());
    }
}
