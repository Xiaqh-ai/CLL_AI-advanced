using System.Collections;
using System.Globalization;
using System.Text;
using AIIsland.Agent.Infrastructure;

namespace AIIsland.Agent.Automation;

/// <summary>CASL 脚本执行时访问 ClassIsland 等能力的宿主接口。</summary>
public interface ICaslHost
{
    Task InvokeActionAsync(
        string actionId,
        IReadOnlyDictionary<string, object> settings,
        CancellationToken cancellationToken);

    bool EvaluateRule(string ruleId, IReadOnlyDictionary<string, object> settings);

    Task NotifyAsync(string title, string body, bool speak, CancellationToken cancellationToken);

    Task SpeakAsync(string text, CancellationToken cancellationToken);

    Task SwitchLayoutAsync(string name, CancellationToken cancellationToken);

    string GetSubjectId(string name);

    object GetSetting(string name);

    DateTime GetNow();

    Task<AiJudgmentResult> JudgeAiAsync(AiJudgmentRequest request, CancellationToken cancellationToken);
}

/// <summary>一次 CASL 脚本执行的结果。</summary>
public sealed class CaslRunResult
{
    public bool Success { get; init; }

    public string Error { get; init; }

    public IReadOnlyList<string> Logs { get; init; } = Array.Empty<string>();

    public int Steps { get; init; }

    public int ActionCalls { get; init; }

    public int RuleCalls { get; init; }

    public long DurationMs { get; init; }
}

/// <summary>CASL 语法校验的结果。</summary>
public sealed class CaslValidationResult
{
    public bool Success { get; init; }

    public string Error { get; init; }

    public int Statements { get; init; }
}

/// <summary>
/// ClassIsland Automation Script Language (CASL) 解释器。
/// 语言设计目标：用类似 C/JavaScript 的小型脚本，直接调用 ClassIsland 行动与规则，
/// 并为通知、语音、组件布局、科目标识等常见自动化能力提供内置函数。
/// </summary>
public static class CaslInterpreter
{
    public const int MaxSourceLength = 200_000;
    public const int MaxSteps = 200_000;
    public const int MaxLoopCount = 100_000;
    public const int MaxLogs = 300;
    public const int MaxLogLength = 4_000;

    // 下面三个成员是 CASL 经典内置函数名，也用于帮助信息。
    public static readonly IReadOnlyList<string> BuiltinNames = new[]
    {
        "action", "rule", "notify", "speak", "switch_layout", "subject_id",
        "get_setting", "sleep", "now", "today", "len", "contains", "log", "assert", "ai_judge",
        "ai_judge_all", "face_monitor_start", "face_monitor_stop"
    };

    public static CaslValidationResult Validate(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return new CaslValidationResult { Success = false, Error = "脚本为空。" };
        }

        if (source.Length > MaxSourceLength)
        {
            return new CaslValidationResult
            {
                Success = false,
                Error = $"脚本过长（最多 {MaxSourceLength} 字符）。"
            };
        }

        try
        {
            var program = new CaslParser(source).ParseProgram();
            return new CaslValidationResult
            {
                Success = true,
                Statements = CountStatements(program)
            };
        }
        catch (CaslScriptException ex)
        {
            return new CaslValidationResult { Success = false, Error = ex.Message };
        }
        catch (Exception ex)
        {
            return new CaslValidationResult { Success = false, Error = "脚本解析失败：" + ex.Message };
        }
    }

    /// <summary>
    /// 执行脚本。未传 <paramref name="host"/> 时使用真实 ClassIsland 能力，并切到 UI 线程执行。
    /// 传入 <paramref name="host"/> 主要用于测试。
    /// </summary>
    public static async Task<CaslRunResult> RunAsync(
        string source,
        CancellationToken cancellationToken = default,
        ICaslHost host = null)
    {
        if (host is not null)
        {
            return await RunCoreAsync(source, host, cancellationToken);
        }

        return await UiThread.InvokeAsync(() =>
            RunCoreAsync(source, ClassIslandCaslHost.Instance, cancellationToken));
    }

    private static async Task<CaslRunResult> RunCoreAsync(
        string source,
        ICaslHost host,
        CancellationToken cancellationToken)
    {
        var started = Environment.TickCount64;

        if (string.IsNullOrWhiteSpace(source))
        {
            return Failure("脚本为空。", started);
        }

        if (source.Length > MaxSourceLength)
        {
            return Failure($"脚本过长（最多 {MaxSourceLength} 字符）。", started);
        }

        CaslBlock program;
        try
        {
            program = new CaslParser(source).ParseProgram();
        }
        catch (CaslScriptException ex)
        {
            return Failure(ex.Message, started);
        }
        catch (Exception ex)
        {
            return Failure("脚本解析失败：" + ex.Message, started);
        }

        var execution = new Execution(program, host, cancellationToken);
        return await execution.RunAsync(started);
    }

    private static int CountStatements(CaslBlock block)
    {
        if (block is null)
        {
            return 0;
        }

        var count = 0;
        foreach (var statement in block.Statements)
        {
            count++;
            switch (statement)
            {
                case CaslBlockStatement blockStatement:
                    count += CountStatements(blockStatement.Block);
                    break;
                case CaslIfStatement ifStatement:
                    count += CountStatements(ifStatement.ThenBlock);
                    if (ifStatement.ElseStatement is CaslBlockStatement elseBlock)
                    {
                        count += CountStatements(elseBlock.Block);
                    }
                    else if (ifStatement.ElseStatement is CaslIfStatement elseIf)
                    {
                        count += 1 + CountStatements(elseIf.ThenBlock);
                    }

                    break;
                case CaslWhileStatement whileStatement:
                    count += CountStatements(whileStatement.Body);
                    break;
                case CaslRepeatStatement repeatStatement:
                    count += CountStatements(repeatStatement.Body);
                    break;
            }
        }

        return count;
    }

    private static CaslRunResult Failure(string error, long started, IReadOnlyList<string> logs = null)
    {
        return new CaslRunResult
        {
            Success = false,
            Error = error,
            Logs = logs ?? Array.Empty<string>(),
            DurationMs = Math.Max(0, Environment.TickCount64 - started)
        };
    }

    private sealed class CaslScope
    {
        private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);
        private readonly CaslScope _parent;

        public CaslScope(CaslScope parent = null)
        {
            _parent = parent;
        }

        public void Define(string name, object value, int line, int column)
        {
            if (_values.ContainsKey(name))
            {
                throw new CaslRuntimeException($"变量「{name}」在当前作用域中已经定义", line, column);
            }

            _values[name] = value;
        }

        public object Get(string name, int line, int column)
        {
            if (_values.TryGetValue(name, out var value))
            {
                return value;
            }

            if (_parent is not null)
            {
                return _parent.Get(name, line, column);
            }

            throw new CaslRuntimeException($"变量「{name}」尚未定义", line, column);
        }

        public void Set(string name, object value, int line, int column)
        {
            if (_values.ContainsKey(name))
            {
                _values[name] = value;
                return;
            }

            if (_parent is not null)
            {
                _parent.Set(name, value, line, column);
                return;
            }

            throw new CaslRuntimeException($"变量「{name}」尚未定义", line, column);
        }
    }

    private sealed class BreakSignal : Exception
    {
    }

    private sealed class ContinueSignal : Exception
    {
    }

    private sealed class ExitSignal : Exception
    {
    }

    private sealed class Execution
    {
        private readonly CaslBlock _program;
        private readonly ICaslHost _host;
        private readonly CancellationToken _cancellationToken;
        private readonly CaslScope _globals = new();
        private readonly List<string> _logs = new();
        private int _steps;
        private int _actionCalls;
        private int _ruleCalls;
        private long _logCharacters;

        public Execution(CaslBlock program, ICaslHost host, CancellationToken cancellationToken)
        {
            _program = program;
            _host = host;
            _cancellationToken = cancellationToken;
        }

        public async Task<CaslRunResult> RunAsync(long started)
        {
            try
            {
                await ExecuteBlockAsync(_program, _globals, createScope: false);
                return Success(started);
            }
            catch (ExitSignal)
            {
                return Success(started);
            }
            catch (BreakSignal)
            {
                return Failure("break 只能在循环中使用。", started);
            }
            catch (ContinueSignal)
            {
                return Failure("continue 只能在循环中使用。", started);
            }
            catch (OperationCanceledException)
            {
                return Failure("执行被取消或超时。", started);
            }
            catch (CaslScriptException ex)
            {
                return Failure(ex.Message, started);
            }
            catch (Exception ex)
            {
                return Failure("执行失败：" + ex.Message, started);
            }
        }

        private CaslRunResult Success(long started)
        {
            return new CaslRunResult
            {
                Success = true,
                Logs = _logs.ToArray(),
                Steps = _steps,
                ActionCalls = _actionCalls,
                RuleCalls = _ruleCalls,
                DurationMs = Math.Max(0, Environment.TickCount64 - started)
            };
        }

        private CaslRunResult Failure(string error, long started)
        {
            return new CaslRunResult
            {
                Success = false,
                Error = error,
                Logs = _logs.ToArray(),
                Steps = _steps,
                ActionCalls = _actionCalls,
                RuleCalls = _ruleCalls,
                DurationMs = Math.Max(0, Environment.TickCount64 - started)
            };
        }

        private void CheckCancellation()
        {
            _cancellationToken.ThrowIfCancellationRequested();
        }

        private void ConsumeStep(int line, int column)
        {
            CheckCancellation();
            _steps++;
            if (_steps > MaxSteps)
            {
                throw new CaslRuntimeException($"执行步数超过上限 {MaxSteps}，可能存在死循环", line, column);
            }
        }

        private async Task ExecuteBlockAsync(CaslBlock block, CaslScope parent, bool createScope)
        {
            var scope = createScope ? new CaslScope(parent) : parent;
            foreach (var statement in block.Statements)
            {
                CheckCancellation();
                ConsumeStep(statement.Line, statement.Column);
                await ExecuteStatementAsync(statement, scope);
            }
        }

        private async Task ExecuteStatementAsync(CaslStatement statement, CaslScope scope)
        {
            switch (statement)
            {
                case CaslEmptyStatement:
                    return;

                case CaslBlockStatement block:
                    await ExecuteBlockAsync(block.Block, scope, createScope: true);
                    return;

                case CaslLetStatement let:
                {
                    var value = await EvaluateAsync(let.Value, scope);
                    scope.Define(let.Name, value, let.Line, let.Column);
                    return;
                }

                case CaslAssignStatement assign:
                {
                    var value = await EvaluateAsync(assign.Value, scope);
                    await AssignAsync(assign.Target, value, scope);
                    return;
                }

                case CaslIfStatement ifStatement:
                {
                    if (IsTruthy(await EvaluateAsync(ifStatement.Condition, scope)))
                    {
                        await ExecuteBlockAsync(ifStatement.ThenBlock, scope, createScope: true);
                    }
                    else if (ifStatement.ElseStatement is not null)
                    {
                        if (ifStatement.ElseStatement is CaslBlockStatement elseBlock)
                        {
                            await ExecuteBlockAsync(elseBlock.Block, scope, createScope: true);
                        }
                        else
                        {
                            await ExecuteStatementAsync(ifStatement.ElseStatement, scope);
                        }
                    }

                    return;
                }

                case CaslWhileStatement whileStatement:
                {
                    while (IsTruthy(await EvaluateAsync(whileStatement.Condition, scope)))
                    {
                        CheckCancellation();
                        ConsumeStep(whileStatement.Line, whileStatement.Column);
                        try
                        {
                            await ExecuteBlockAsync(whileStatement.Body, scope, createScope: true);
                        }
                        catch (ContinueSignal)
                        {
                            continue;
                        }
                        catch (BreakSignal)
                        {
                            break;
                        }
                    }

                    return;
                }

                case CaslRepeatStatement repeatStatement:
                {
                    var countValue = await EvaluateAsync(repeatStatement.Count, scope);
                    var count = RequireNumber(countValue, repeatStatement.Count, "repeat 的次数");
                    if (count < 0 || Math.Abs(count - Math.Truncate(count)) > 1e-9)
                    {
                        throw new CaslRuntimeException("repeat 的次数必须是非负整数", repeatStatement.Line, repeatStatement.Column);
                    }

                    if (count > MaxLoopCount)
                    {
                        throw new CaslRuntimeException(
                            $"repeat 次数不能超过 {MaxLoopCount}",
                            repeatStatement.Line,
                            repeatStatement.Column);
                    }

                    for (var i = 0L; i < (long)count; i++)
                    {
                        CheckCancellation();
                        ConsumeStep(repeatStatement.Line, repeatStatement.Column);
                        var iterationScope = new CaslScope(scope);
                        if (!string.IsNullOrEmpty(repeatStatement.IndexName))
                        {
                            iterationScope.Define(
                                repeatStatement.IndexName,
                                (double)i,
                                repeatStatement.Line,
                                repeatStatement.Column);
                        }

                        try
                        {
                            await ExecuteBlockAsync(repeatStatement.Body, iterationScope, createScope: true);
                        }
                        catch (ContinueSignal)
                        {
                            continue;
                        }
                        catch (BreakSignal)
                        {
                            break;
                        }
                    }

                    return;
                }

                case CaslBreakStatement:
                    throw new BreakSignal();

                case CaslContinueStatement:
                    throw new ContinueSignal();

                case CaslExitStatement:
                    throw new ExitSignal();

                case CaslExpressionStatement expressionStatement:
                    await EvaluateAsync(expressionStatement.Expression, scope);
                    return;

                default:
                    throw new CaslRuntimeException("不支持的语句类型", statement.Line, statement.Column);
            }
        }

        private async Task AssignAsync(CaslExpression target, object value, CaslScope scope)
        {
            switch (target)
            {
                case CaslVariableExpression variable:
                    scope.Set(variable.Name, value, variable.Line, variable.Column);
                    return;

                case CaslMemberExpression member:
                {
                    var container = await EvaluateAsync(member.Target, scope);
                    if (container is not Dictionary<string, object> map)
                    {
                        throw new CaslRuntimeException("只能给映射的成员赋值", member.Line, member.Column);
                    }

                    map[member.Member] = value;
                    return;
                }

                case CaslIndexExpression indexExpression:
                {
                    var container = await EvaluateAsync(indexExpression.Target, scope);
                    var index = await EvaluateAsync(indexExpression.Index, scope);
                    if (container is List<object> list)
                    {
                        var position = RequireListIndex(index, list.Count, indexExpression.Index);
                        list[position] = value;
                        return;
                    }

                    if (container is Dictionary<string, object> map)
                    {
                        if (index is not string key)
                        {
                            throw new CaslRuntimeException("映射的下标必须是字符串", indexExpression.Line, indexExpression.Column);
                        }

                        map[key] = value;
                        return;
                    }

                    throw new CaslRuntimeException(
                        "只有列表或映射可以用下标赋值",
                        indexExpression.Line,
                        indexExpression.Column);
                }

                default:
                    throw new CaslRuntimeException("无效的赋值目标", target.Line, target.Column);
            }
        }

        private async Task<object> EvaluateAsync(CaslExpression expression, CaslScope scope)
        {
            CheckCancellation();

            switch (expression)
            {
                case CaslLiteralExpression literal:
                    return literal.Value;

                case CaslVariableExpression variable:
                    return scope.Get(variable.Name, variable.Line, variable.Column);

                case CaslListExpression listExpression:
                {
                    var items = new List<object>();
                    foreach (var item in listExpression.Items)
                    {
                        items.Add(await EvaluateAsync(item, scope));
                    }

                    return items;
                }

                case CaslMapExpression mapExpression:
                {
                    var map = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (var entry in mapExpression.Entries)
                    {
                        if (map.ContainsKey(entry.Key))
                        {
                            throw new CaslRuntimeException(
                                $"映射中重复的键「{entry.Key}」",
                                mapExpression.Line,
                                mapExpression.Column);
                        }

                        map[entry.Key] = await EvaluateAsync(entry.Value, scope);
                    }

                    return map;
                }

                case CaslUnaryExpression unary:
                    return await EvaluateUnaryAsync(unary, scope);

                case CaslBinaryExpression binary:
                    return await EvaluateBinaryAsync(binary, scope);

                case CaslCallExpression call:
                    return await EvaluateCallAsync(call, scope);

                case CaslMemberExpression member:
                {
                    var target = await EvaluateAsync(member.Target, scope);
                    return ReadMember(target, member);
                }

                case CaslIndexExpression indexExpression:
                {
                    var target = await EvaluateAsync(indexExpression.Target, scope);
                    var index = await EvaluateAsync(indexExpression.Index, scope);
                    return ReadIndex(target, index, indexExpression);
                }

                default:
                    throw new CaslRuntimeException("不支持的表达式类型", expression.Line, expression.Column);
            }
        }

        private async Task<object> EvaluateUnaryAsync(CaslUnaryExpression expression, CaslScope scope)
        {
            var operand = await EvaluateAsync(expression.Operand, scope);
            switch (expression.Operator)
            {
                case "!":
                    return !IsTruthy(operand);
                case "-":
                    return -RequireNumber(operand, expression.Operand, "一元负号");
                case "+":
                    return RequireNumber(operand, expression.Operand, "一元正号");
                case "await":
                    return operand;
                default:
                    throw new CaslRuntimeException("未知的一元运算符", expression.Line, expression.Column);
            }
        }

        private async Task<object> EvaluateBinaryAsync(CaslBinaryExpression expression, CaslScope scope)
        {
            if (expression.Operator == "&&")
            {
                var left = await EvaluateAsync(expression.Left, scope);
                if (!IsTruthy(left))
                {
                    return false;
                }

                return IsTruthy(await EvaluateAsync(expression.Right, scope));
            }

            if (expression.Operator == "||")
            {
                var left = await EvaluateAsync(expression.Left, scope);
                if (IsTruthy(left))
                {
                    return true;
                }

                return IsTruthy(await EvaluateAsync(expression.Right, scope));
            }

            var leftValue = await EvaluateAsync(expression.Left, scope);
            var rightValue = await EvaluateAsync(expression.Right, scope);
            switch (expression.Operator)
            {
                case "+":
                    if (leftValue is string || rightValue is string)
                    {
                        return ToDisplayString(leftValue) + ToDisplayString(rightValue);
                    }

                    if (leftValue is List<object> leftList && rightValue is List<object> rightList)
                    {
                        return leftList.Concat(rightList).ToList();
                    }

                    return RequireNumber(leftValue, expression.Left, "+") +
                           RequireNumber(rightValue, expression.Right, "+");
                case "-":
                    return RequireNumber(leftValue, expression.Left, "-") -
                           RequireNumber(rightValue, expression.Right, "-");
                case "*":
                    return RequireNumber(leftValue, expression.Left, "*") *
                           RequireNumber(rightValue, expression.Right, "*");
                case "/":
                {
                    var divisor = RequireNumber(rightValue, expression.Right, "/");
                    if (divisor == 0)
                    {
                        throw new CaslRuntimeException("不能除以 0", expression.Line, expression.Column);
                    }

                    return RequireNumber(leftValue, expression.Left, "/") / divisor;
                }
                case "%":
                {
                    var divisor = RequireNumber(rightValue, expression.Right, "%");
                    if (divisor == 0)
                    {
                        throw new CaslRuntimeException("不能对 0 取余", expression.Line, expression.Column);
                    }

                    return RequireNumber(leftValue, expression.Left, "%") % divisor;
                }
                case "==":
                    return ValuesEqual(leftValue, rightValue);
                case "!=":
                    return !ValuesEqual(leftValue, rightValue);
                case "<":
                case "<=":
                case ">":
                case ">=":
                    return Compare(leftValue, rightValue, expression);
                default:
                    throw new CaslRuntimeException("未知的二元运算符", expression.Line, expression.Column);
            }
        }

        private async Task<object> EvaluateCallAsync(CaslCallExpression call, CaslScope scope)
        {
            var args = new List<object>();
            foreach (var argument in call.Arguments)
            {
                args.Add(await EvaluateAsync(argument, scope));
            }

            var name = call.Name.ToLowerInvariant();
            switch (name)
            {
                case "action":
                    return await ExecuteActionAsync(call, args);
                case "rule":
                    return ExecuteRule(call, args);
                case "notify":
                    return await NotifyAsync(call, args);
                case "speak":
                    return await SpeakAsync(call, args);
                case "switch_layout":
                    return await SwitchLayoutAsync(call, args);
                case "subject_id":
                    return SubjectId(call, args);
                case "get_setting":
                    return GetSetting(call, args);
                case "sleep":
                    return await SleepAsync(call, args);
                case "now":
                    RequireArgumentCount(call, args, 0, 0);
                    return _host.GetNow().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                case "today":
                    RequireArgumentCount(call, args, 0, 0);
                    return _host.GetNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                case "len":
                    return Length(call, args);
                case "contains":
                    return Contains(call, args);
                case "log":
                    return Log(call, args);
                case "assert":
                    return Assert(call, args);
                case "ai_judge":
                    return await AiJudgeAsync(call, args);
                case "ai_judge_all":
                    return await AiJudgeAllAsync(call, args);
                case "face_monitor_start":
                    return await FaceMonitorStartAsync(call, args);
                case "face_monitor_stop":
                    return await FaceMonitorStopAsync(call, args);
                default:
                    throw new CaslRuntimeException(
                        $"未知函数「{call.Name}」。CASL 内置函数有：{string.Join("、", BuiltinNames)}",
                        call.Line,
                        call.Column);
            }
        }

        private async Task<object> ExecuteActionAsync(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 1, 2);
            var id = RequireString(args[0], call, "action 的第一个参数");
            var settings = args.Count == 2 ? RequireMap(args[1], call, "action 的第二个参数", allowNull: true) : new Dictionary<string, object>();
            try
            {
                await _host.InvokeActionAsync(id, settings, _cancellationToken);
                _actionCalls++;
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (CaslScriptException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new CaslRuntimeException($"action(\"{id}\") 执行失败：{ex.Message}", call.Line, call.Column);
            }
        }

        /// <summary>
        /// 控制型语句：启动 SystemTools 后台低帧率人脸监控。立即返回，监控由插件后台服务持续运行，
        /// 直到 face_monitor_stop()（或 SystemTools.FaceExpressionMonitorStop 行动）停止。
        /// </summary>
        private async Task<object> FaceMonitorStartAsync(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 0, 1);
            var settings = args.Count == 1
                ? RequireMap(args[0], call, "face_monitor_start 的参数", allowNull: false)
                : new Dictionary<string, object>();
            try
            {
                await _host.InvokeActionAsync("SystemTools.FaceExpressionMonitorStart", settings, _cancellationToken);
                _actionCalls++;
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (CaslScriptException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new CaslRuntimeException($"face_monitor_start 失败：{ex.Message}", call.Line, call.Column);
            }
        }

        /// <summary>控制型语句：停止由 face_monitor_start 启动的后台人脸监控；没有运行时安全返回 true。</summary>
        private async Task<object> FaceMonitorStopAsync(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 0, 0);
            try
            {
                await _host.InvokeActionAsync(
                    "SystemTools.FaceExpressionMonitorStop",
                    new Dictionary<string, object>(),
                    _cancellationToken);
                _actionCalls++;
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (CaslScriptException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new CaslRuntimeException($"face_monitor_stop 失败：{ex.Message}", call.Line, call.Column);
            }
        }

        private object ExecuteRule(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 1, 2);
            var id = RequireString(args[0], call, "rule 的第一个参数");
            var settings = args.Count == 2 ? RequireMap(args[1], call, "rule 的第二个参数", allowNull: true) : new Dictionary<string, object>();
            try
            {
                var result = _host.EvaluateRule(id, settings);
                _ruleCalls++;
                return result;
            }
            catch (CaslScriptException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new CaslRuntimeException($"rule(\"{id}\") 执行失败：{ex.Message}", call.Line, call.Column);
            }
        }

        private async Task<object> NotifyAsync(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 2, 3);
            var title = RequireString(args[0], call, "notify 的第一个参数");
            var body = RequireString(args[1], call, "notify 的第二个参数");
            var speak = args.Count >= 3 && RequireBool(args[2], call, "notify 的第三个参数");
            try
            {
                await _host.NotifyAsync(title, body, speak, _cancellationToken);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new CaslRuntimeException("notify 执行失败：" + ex.Message, call.Line, call.Column);
            }
        }

        private async Task<object> SpeakAsync(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 1, 1);
            var text = RequireString(args[0], call, "speak 的第一个参数");
            try
            {
                await _host.SpeakAsync(text, _cancellationToken);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new CaslRuntimeException("speak 执行失败：" + ex.Message, call.Line, call.Column);
            }
        }

        private async Task<object> SwitchLayoutAsync(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 1, 1);
            var name = RequireString(args[0], call, "switch_layout 的第一个参数");
            try
            {
                await _host.SwitchLayoutAsync(name, _cancellationToken);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new CaslRuntimeException("switch_layout 执行失败：" + ex.Message, call.Line, call.Column);
            }
        }

        private object SubjectId(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 1, 1);
            var name = RequireString(args[0], call, "subject_id 的第一个参数");
            try
            {
                return _host.GetSubjectId(name);
            }
            catch (Exception ex)
            {
                throw new CaslRuntimeException("subject_id 执行失败：" + ex.Message, call.Line, call.Column);
            }
        }

        private object GetSetting(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 1, 1);
            var name = RequireString(args[0], call, "get_setting 的第一个参数");
            try
            {
                return _host.GetSetting(name);
            }
            catch (Exception ex)
            {
                throw new CaslRuntimeException("get_setting 执行失败：" + ex.Message, call.Line, call.Column);
            }
        }

        private async Task<object> SleepAsync(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 1, 1);
            var seconds = RequireNumber(args[0], call.Arguments[0], "sleep 的参数");
            if (seconds < 0 || seconds > 3600)
            {
                throw new CaslRuntimeException("sleep 的秒数必须在 0 到 3600 之间", call.Line, call.Column);
            }

            await Task.Delay(TimeSpan.FromSeconds(seconds), _cancellationToken);
            return null;
        }

        /// <summary>
        /// await ai_judge("问题") / ai_judge("问题", 图片或图片列表, "主题")
        /// 返回 true（AI 明确回答 yes）或 false（明确回答 no）。失败会抛出脚本错误，不会伪装成 false。
        /// 填写第三个参数（主题）时，同时把结果发布给 ClassIsland 的「AIIsland · AI 判断结果」触发器。
        /// </summary>
        private async Task<object> AiJudgeAsync(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 1, 3);
            var question = RequireString(args[0], call, "ai_judge 的问题").Trim();
            if (question.Length == 0)
            {
                throw new CaslRuntimeException("ai_judge 的问题不能为空", call.Line, call.Column);
            }

            if (question.Length > AiJudgeService.MaxQuestionChars)
            {
                throw new CaslRuntimeException(
                    $"ai_judge 的问题过长（最多 {AiJudgeService.MaxQuestionChars} 个字符）",
                    call.Line,
                    call.Column);
            }

            var images = new List<string>();
            if (args.Count >= 2 && args[1] is not null)
            {
                if (args[1] is string single)
                {
                    if (!string.IsNullOrWhiteSpace(single))
                    {
                        images.Add(single.Trim());
                    }
                }
                else if (args[1] is List<object> list)
                {
                    foreach (var item in list)
                    {
                        if (item is not string path || string.IsNullOrWhiteSpace(path))
                        {
                            throw new CaslRuntimeException(
                                "ai_judge 的图片列表只能包含非空的字符串路径",
                                call.Line,
                                call.Column);
                        }

                        images.Add(path.Trim());
                    }
                }
                else
                {
                    throw new CaslRuntimeException(
                        "ai_judge 的第二个参数必须是图片路径字符串、路径列表或 null",
                        call.Line,
                        call.Column);
                }
            }

            if (images.Count > AiJudgeService.MaxImages)
            {
                throw new CaslRuntimeException(
                    $"ai_judge 最多附带 {AiJudgeService.MaxImages} 张图片",
                    call.Line,
                    call.Column);
            }

            var topic = string.Empty;
            if (args.Count >= 3 && args[2] is not null)
            {
                topic = RequireString(args[2], call, "ai_judge 的主题").Trim();
                if (topic.Length > AiJudgeService.MaxTopicChars)
                {
                    throw new CaslRuntimeException(
                        $"ai_judge 的主题过长（最多 {AiJudgeService.MaxTopicChars} 个字符）",
                        call.Line,
                        call.Column);
                }
            }

            AiJudgmentResult result;
            try
            {
                result = await _host.JudgeAiAsync(new AiJudgmentRequest
                {
                    Question = question,
                    ImagePaths = images,
                    Topic = topic,
                    Source = "casl"
                }, _cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new CaslRuntimeException("ai_judge 调用失败：" + ex.Message, call.Line, call.Column);
            }

            if (result is null)
            {
                throw new CaslRuntimeException("ai_judge 没有返回判断结果", call.Line, call.Column);
            }

            if (!result.Success)
            {
                throw new CaslRuntimeException(
                    "ai_judge 失败：" + (string.IsNullOrWhiteSpace(result.Error) ? "AI 未给出明确的 yes / no。" : result.Error),
                    call.Line,
                    call.Column);
            }

            var summary = "AI 判断：" + (result.IsYes ? "是（yes）" : "否（no）");
            if (!string.IsNullOrWhiteSpace(result.Reason))
            {
                summary += "；依据：" + result.Reason;
            }

            if (result.TriggerPublished)
            {
                summary += $"；已发布触发事件（主题 {result.Topic}，订阅 {result.TriggerSubscriberCount}）";
            }

            AppendLog(summary);
            return result.IsYes;
        }

        /// <summary>
        /// 批量 AI 判断：遍历目标文件夹顶层的所有受支持图片，逐张调用 AI（每张一次请求）；
        /// 每张成功后立即删除该图片（识别结束通常文件夹已清空）；任何一张失败则中止并保留失败图片供重试。
        /// 返回 true 表示至少有一张回答 yes；false 表示全部 no 或目录为空。不支持主题参数。
        /// </summary>
        private async Task<object> AiJudgeAllAsync(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 2, 2);
            var question = RequireString(args[0], call, "ai_judge_all 的问题").Trim();
            if (question.Length == 0)
            {
                throw new CaslRuntimeException("ai_judge_all 的问题不能为空", call.Line, call.Column);
            }

            if (question.Length > AiJudgeService.MaxQuestionChars)
            {
                throw new CaslRuntimeException(
                    $"ai_judge_all 的问题过长（最多 {AiJudgeService.MaxQuestionChars} 个字符）",
                    call.Line,
                    call.Column);
            }

            var folderArg = RequireString(args[1], call, "ai_judge_all 的文件夹").Trim().Trim('"');
            if (folderArg.Length == 0)
            {
                throw new CaslRuntimeException("ai_judge_all 的文件夹不能为空", call.Line, call.Column);
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(folderArg));
            }
            catch (Exception ex)
            {
                throw new CaslRuntimeException($"ai_judge_all 的文件夹路径无效：{folderArg}（{ex.Message}）", call.Line, call.Column);
            }

            if (!Directory.Exists(fullPath))
            {
                throw new CaslRuntimeException($"ai_judge_all 的文件夹不存在：{fullPath}", call.Line, call.Column);
            }

            var trimmedPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var rootPath = (Path.GetPathRoot(fullPath) ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (trimmedPath.Length == 0 || string.Equals(trimmedPath, rootPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new CaslRuntimeException("ai_judge_all 拒绝遍历并清空磁盘根目录，请传入专门的人脸帧文件夹。", call.Line, call.Column);
            }

            IReadOnlyList<string> files;
            try
            {
                files = AiJudgeService.EnumerateFolderImages(fullPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new CaslRuntimeException($"ai_judge_all 无法读取文件夹「{fullPath}」：{ex.Message}", call.Line, call.Column);
            }

            if (files.Count == 0)
            {
                AppendLog($"AI 批量判断：文件夹「{fullPath}」里没有图片，未调用 AI，也未删除任何内容。");
                return false;
            }

            int yesCount = 0;
            int noCount = 0;
            string firstYesReason = string.Empty;
            string lastModel = string.Empty;
            for (int i = 0; i < files.Count; i++)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                var file = files[i];
                var fileName = Path.GetFileName(file);
                AiJudgmentResult result;
                try
                {
                    result = await _host.JudgeAiAsync(new AiJudgmentRequest
                    {
                        Question = question,
                        ImagePaths = new[] { file },
                        Topic = string.Empty,
                        Source = "casl"
                    }, _cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new CaslRuntimeException(
                        $"ai_judge_all 处理第 {i + 1}/{files.Count} 张图片「{fileName}」失败：{ex.Message}；已成功处理的图片已清理，失败图片及未处理图片保留。",
                        call.Line,
                        call.Column);
                }

                if (result is null)
                {
                    throw new CaslRuntimeException(
                        $"ai_judge_all 处理第 {i + 1}/{files.Count} 张图片「{fileName}」没有返回判断结果；已成功处理的图片已清理，该图片保留。",
                        call.Line,
                        call.Column);
                }

                if (!result.Success)
                {
                    throw new CaslRuntimeException(
                        $"ai_judge_all 第 {i + 1}/{files.Count} 张图片「{fileName}」判断失败：" +
                        (string.IsNullOrWhiteSpace(result.Error) ? "AI 未给出明确的 yes / no。" : result.Error) +
                        "；已成功处理的图片已清理，失败图片及未处理图片保留供重试。",
                        call.Line,
                        call.Column);
                }

                if (!string.IsNullOrWhiteSpace(result.Model))
                {
                    lastModel = result.Model;
                }

                if (result.IsYes)
                {
                    yesCount++;
                    if (string.IsNullOrWhiteSpace(firstYesReason) && !string.IsNullOrWhiteSpace(result.Reason))
                    {
                        firstYesReason = result.Reason;
                    }
                }
                else
                {
                    noCount++;
                }

                // 每张判断成功后立即清理，确保下一轮不会重复分析同一张图。
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex)
                {
                    throw new CaslRuntimeException(
                        $"ai_judge_all 已判断第 {i + 1}/{files.Count} 张图片「{fileName}」，但清理该图片失败：{ex.Message}；请检查文件占用与权限。",
                        call.Line,
                        call.Column);
                }

                var singleSummary = $"AI 批量判断 [{i + 1}/{files.Count}] {fileName}：" + (result.IsYes ? "是（yes）" : "否（no）");
                if (!string.IsNullOrWhiteSpace(result.Reason))
                {
                    singleSummary += "；依据：" + result.Reason;
                }

                AppendLog(singleSummary);
            }

            var anyYes = yesCount > 0;
            var summary = $"AI 批量判断完成：遍历 {files.Count} 张图片，yes {yesCount}、no {noCount}；已清理 {yesCount + noCount} 张图片" +
                          (string.IsNullOrWhiteSpace(lastModel) ? string.Empty : $"；模型 {lastModel}");
            if (anyYes && !string.IsNullOrWhiteSpace(firstYesReason))
            {
                summary += $"；首条 yes 依据：{firstYesReason}";
            }

            AppendLog(summary);
            return anyYes;
        }

        private void AppendLog(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || _logs.Count >= MaxLogs)
            {
                return;
            }

            if (text.Length > MaxLogLength)
            {
                text = text.Substring(0, MaxLogLength) + "…";
            }

            if (_logCharacters + text.Length > 80_000)
            {
                return;
            }

            _logs.Add(text);
            _logCharacters += text.Length;
        }

        private static object Length(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 1, 1);
            return args[0] switch
            {
                string text => (double)text.Length,
                List<object> list => (double)list.Count,
                Dictionary<string, object> map => (double)map.Count,
                _ => throw new CaslRuntimeException("len 只接受字符串、列表或映射", call.Line, call.Column)
            };
        }

        private static object Contains(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 2, 2);
            switch (args[0])
            {
                case string text:
                    return text.Contains(RequireString(args[1], call, "contains 的第二个参数"), StringComparison.Ordinal);
                case List<object> list:
                    return list.Any(item => ValuesEqual(item, args[1]));
                case Dictionary<string, object> map:
                    return map.ContainsKey(RequireString(args[1], call, "contains 的第二个参数"));
                default:
                    throw new CaslRuntimeException("contains 的第一个参数必须是字符串、列表或映射", call.Line, call.Column);
            }
        }

        private object Log(CaslCallExpression call, List<object> args)
        {
            if (args.Count == 0)
            {
                throw new CaslRuntimeException("log 至少需要一个参数", call.Line, call.Column);
            }

            if (_logs.Count >= MaxLogs)
            {
                return null;
            }

            var text = string.Join(" ", args.Select(ToDisplayString));
            if (text.Length > MaxLogLength)
            {
                text = text.Substring(0, MaxLogLength) + "…";
            }

            if (_logCharacters + text.Length > 80_000)
            {
                return null;
            }

            _logs.Add(text);
            _logCharacters += text.Length;
            return null;
        }

        private static object Assert(CaslCallExpression call, List<object> args)
        {
            RequireArgumentCount(call, args, 1, 2);
            if (IsTruthy(args[0]))
            {
                return true;
            }

            var message = args.Count == 2
                ? RequireString(args[1], call, "assert 的第二个参数")
                : "断言失败";
            throw new CaslRuntimeException(message, call.Line, call.Column);
        }

        private static string RequireString(object value, CaslExpression node, string description)
        {
            if (value is string text)
            {
                return text;
            }

            throw new CaslRuntimeException($"{description}必须是字符串", node.Line, node.Column);
        }

        private static string RequireString(object value, CaslCallExpression node, string description)
        {
            return RequireString(value, (CaslExpression)node, description);
        }

        private static bool RequireBool(object value, CaslCallExpression node, string description)
        {
            if (value is bool boolean)
            {
                return boolean;
            }

            throw new CaslRuntimeException($"{description}必须是 true 或 false", node.Line, node.Column);
        }

        private static double RequireNumber(object value, CaslExpression node, string description)
        {
            if (value is double number)
            {
                return number;
            }

            if (value is int || value is long || value is float || value is decimal)
            {
                return Convert.ToDouble(value, CultureInfo.InvariantCulture);
            }

            throw new CaslRuntimeException($"{description}必须是数字", node.Line, node.Column);
        }

        private static Dictionary<string, object> RequireMap(
            object value,
            CaslCallExpression node,
            string description,
            bool allowNull)
        {
            if (value is null && allowNull)
            {
                return new Dictionary<string, object>();
            }

            if (value is Dictionary<string, object> map)
            {
                return map;
            }

            throw new CaslRuntimeException($"{description}必须是映射（对象）", node.Line, node.Column);
        }

        private static void RequireArgumentCount(
            CaslCallExpression call,
            List<object> args,
            int min,
            int max)
        {
            if (args.Count < min || args.Count > max)
            {
                var expected = min == max ? min.ToString() : $"{min}–{max}";
                throw new CaslRuntimeException(
                    $"{call.Name} 需要 {expected} 个参数，实际收到 {args.Count} 个",
                    call.Line,
                    call.Column);
            }
        }

        private static int RequireListIndex(object value, int count, CaslExpression node)
        {
            var number = RequireNumber(value, node, "列表下标");
            if (Math.Abs(number - Math.Truncate(number)) > 1e-9)
            {
                throw new CaslRuntimeException("列表下标必须是整数", node.Line, node.Column);
            }

            var index = (int)number;
            if (index < 0)
            {
                index += count;
            }

            if (index < 0 || index >= count)
            {
                throw new CaslRuntimeException($"列表下标越界（长度 {count}）", node.Line, node.Column);
            }

            return index;
        }

        private static object ReadMember(object target, CaslMemberExpression expression)
        {
            if (target is null)
            {
                throw new CaslRuntimeException("不能读取 null 的成员", expression.Line, expression.Column);
            }

            if (expression.Member == "length")
            {
                if (target is string text) return (double)text.Length;
                if (target is List<object> list) return (double)list.Count;
                if (target is Dictionary<string, object> map) return (double)map.Count;
            }

            if (target is Dictionary<string, object> dictionary)
            {
                return dictionary.TryGetValue(expression.Member, out var value) ? value : null;
            }

            throw new CaslRuntimeException(
                $"类型 {target.GetType().Name} 没有成员「{expression.Member}」",
                expression.Line,
                expression.Column);
        }

        private static object ReadIndex(object target, object index, CaslIndexExpression expression)
        {
            if (target is List<object> list)
            {
                var position = RequireListIndex(index, list.Count, expression.Index);
                return list[position];
            }

            if (target is Dictionary<string, object> map)
            {
                var key = index as string;
                if (key is null)
                {
                    throw new CaslRuntimeException("映射的下标必须是字符串", expression.Line, expression.Column);
                }

                return map.TryGetValue(key, out var value) ? value : null;
            }

            if (target is string text)
            {
                var position = RequireListIndex(index, text.Length, expression.Index);
                return text[position].ToString();
            }

            throw new CaslRuntimeException(
                "只有列表、映射或字符串可以用下标访问",
                expression.Line,
                expression.Column);
        }

        private static bool IsTruthy(object value)
        {
            switch (value)
            {
                case null:
                    return false;
                case bool boolean:
                    return boolean;
                case double number:
                    return number != 0 && !double.IsNaN(number);
                case string text:
                    return text.Length > 0;
                case List<object> list:
                    return list.Count > 0;
                case Dictionary<string, object> map:
                    return map.Count > 0;
                default:
                    return true;
            }
        }

        private static bool ValuesEqual(object left, object right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left is null || right is null)
            {
                return false;
            }

            if (IsNumber(left) && IsNumber(right))
            {
                return Math.Abs(Convert.ToDouble(left, CultureInfo.InvariantCulture) -
                                Convert.ToDouble(right, CultureInfo.InvariantCulture)) < 1e-9;
            }

            if (left is string ls && right is string rs)
            {
                return string.Equals(ls, rs, StringComparison.Ordinal);
            }

            if (left is bool lb && right is bool rb)
            {
                return lb == rb;
            }

            if (left is List<object> ll && right is List<object> rl)
            {
                return ll.Count == rl.Count && ll.Zip(rl, ValuesEqual).All(x => x);
            }

            if (left is Dictionary<string, object> lm && right is Dictionary<string, object> rm)
            {
                return lm.Count == rm.Count &&
                       lm.All(pair =>
                           rm.TryGetValue(pair.Key, out var value) && ValuesEqual(pair.Value, value));
            }

            return false;
        }

        private static bool Compare(object left, object right, CaslBinaryExpression expression)
        {
            int comparison;
            if (IsNumber(left) && IsNumber(right))
            {
                comparison = Convert.ToDouble(left, CultureInfo.InvariantCulture)
                    .CompareTo(Convert.ToDouble(right, CultureInfo.InvariantCulture));
            }
            else if (left is string ls && right is string rs)
            {
                comparison = string.Compare(ls, rs, StringComparison.Ordinal);
            }
            else
            {
                throw new CaslRuntimeException(
                    "比较运算要求两边都是数字或都是字符串",
                    expression.Line,
                    expression.Column);
            }

            return expression.Operator switch
            {
                "<" => comparison < 0,
                "<=" => comparison <= 0,
                ">" => comparison > 0,
                _ => comparison >= 0
            };
        }

        private static bool IsNumber(object value)
        {
            return value is double or int or long or float or decimal;
        }

        private static string ToDisplayString(object value)
        {
            switch (value)
            {
                case null:
                    return "null";
                case string text:
                    return text;
                case bool boolean:
                    return boolean ? "true" : "false";
                case double number:
                    return number.ToString("G15", CultureInfo.InvariantCulture);
                case List<object> list:
                    return "[" + string.Join(", ", list.Select(ToDisplayString)) + "]";
                case Dictionary<string, object> map:
                    return "{" + string.Join(", ", map.Select(pair =>
                        pair.Key + ": " + ToDisplayString(pair.Value))) + "}";
                default:
                    return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            }
        }
    }
}
