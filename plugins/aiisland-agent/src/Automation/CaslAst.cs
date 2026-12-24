using System.Collections;

namespace AIIsland.Agent.Automation;

internal abstract class CaslExpression
{
    protected CaslExpression(int line, int column)
    {
        Line = line;
        Column = column;
    }

    public int Line { get; }

    public int Column { get; }
}

internal sealed class CaslLiteralExpression : CaslExpression
{
    public CaslLiteralExpression(object value, int line, int column)
        : base(line, column)
    {
        Value = value;
    }

    public object Value { get; }
}

internal sealed class CaslVariableExpression : CaslExpression
{
    public CaslVariableExpression(string name, int line, int column)
        : base(line, column)
    {
        Name = name;
    }

    public string Name { get; }
}

internal sealed class CaslListExpression : CaslExpression
{
    public CaslListExpression(List<CaslExpression> items, int line, int column)
        : base(line, column)
    {
        Items = items;
    }

    public List<CaslExpression> Items { get; }
}

internal sealed class CaslMapExpression : CaslExpression
{
    public CaslMapExpression(List<KeyValuePair<string, CaslExpression>> entries, int line, int column)
        : base(line, column)
    {
        Entries = entries;
    }

    public List<KeyValuePair<string, CaslExpression>> Entries { get; }
}

internal sealed class CaslUnaryExpression : CaslExpression
{
    public CaslUnaryExpression(string op, CaslExpression operand, int line, int column)
        : base(line, column)
    {
        Operator = op;
        Operand = operand;
    }

    public string Operator { get; }

    public CaslExpression Operand { get; }
}

internal sealed class CaslBinaryExpression : CaslExpression
{
    public CaslBinaryExpression(string op, CaslExpression left, CaslExpression right, int line, int column)
        : base(line, column)
    {
        Operator = op;
        Left = left;
        Right = right;
    }

    public string Operator { get; }

    public CaslExpression Left { get; }

    public CaslExpression Right { get; }
}

internal sealed class CaslCallExpression : CaslExpression
{
    public CaslCallExpression(string name, List<CaslExpression> arguments, int line, int column)
        : base(line, column)
    {
        Name = name;
        Arguments = arguments;
    }

    public string Name { get; }

    public List<CaslExpression> Arguments { get; }
}

internal sealed class CaslMemberExpression : CaslExpression
{
    public CaslMemberExpression(CaslExpression target, string member, int line, int column)
        : base(line, column)
    {
        Target = target;
        Member = member;
    }

    public CaslExpression Target { get; }

    public string Member { get; }
}

internal sealed class CaslIndexExpression : CaslExpression
{
    public CaslIndexExpression(CaslExpression target, CaslExpression index, int line, int column)
        : base(line, column)
    {
        Target = target;
        Index = index;
    }

    public CaslExpression Target { get; }

    public CaslExpression Index { get; }
}

internal abstract class CaslStatement
{
    protected CaslStatement(int line, int column)
    {
        Line = line;
        Column = column;
    }

    public int Line { get; }

    public int Column { get; }
}

internal sealed class CaslBlock
{
    public CaslBlock(List<CaslStatement> statements, int line, int column)
    {
        Statements = statements;
        Line = line;
        Column = column;
    }

    public List<CaslStatement> Statements { get; }

    public int Line { get; }

    public int Column { get; }
}

internal sealed class CaslEmptyStatement : CaslStatement
{
    public CaslEmptyStatement(int line, int column)
        : base(line, column)
    {
    }
}

internal sealed class CaslBlockStatement : CaslStatement
{
    public CaslBlockStatement(CaslBlock block)
        : base(block.Line, block.Column)
    {
        Block = block;
    }

    public CaslBlock Block { get; }
}

internal sealed class CaslLetStatement : CaslStatement
{
    public CaslLetStatement(string name, CaslExpression value, int line, int column)
        : base(line, column)
    {
        Name = name;
        Value = value;
    }

    public string Name { get; }

    public CaslExpression Value { get; }
}

internal sealed class CaslAssignStatement : CaslStatement
{
    public CaslAssignStatement(CaslExpression target, CaslExpression value, int line, int column)
        : base(line, column)
    {
        Target = target;
        Value = value;
    }

    public CaslExpression Target { get; }

    public CaslExpression Value { get; }
}

internal sealed class CaslIfStatement : CaslStatement
{
    public CaslIfStatement(
        CaslExpression condition,
        CaslBlock thenBlock,
        CaslStatement elseStatement,
        int line,
        int column)
        : base(line, column)
    {
        Condition = condition;
        ThenBlock = thenBlock;
        ElseStatement = elseStatement;
    }

    public CaslExpression Condition { get; }

    public CaslBlock ThenBlock { get; }

    public CaslStatement ElseStatement { get; }
}

internal sealed class CaslWhileStatement : CaslStatement
{
    public CaslWhileStatement(CaslExpression condition, CaslBlock body, int line, int column)
        : base(line, column)
    {
        Condition = condition;
        Body = body;
    }

    public CaslExpression Condition { get; }

    public CaslBlock Body { get; }
}

internal sealed class CaslRepeatStatement : CaslStatement
{
    public CaslRepeatStatement(CaslExpression count, string indexName, CaslBlock body, int line, int column)
        : base(line, column)
    {
        Count = count;
        IndexName = indexName;
        Body = body;
    }

    public CaslExpression Count { get; }

    public string IndexName { get; }

    public CaslBlock Body { get; }
}

internal sealed class CaslBreakStatement : CaslStatement
{
    public CaslBreakStatement(int line, int column)
        : base(line, column)
    {
    }
}

internal sealed class CaslContinueStatement : CaslStatement
{
    public CaslContinueStatement(int line, int column)
        : base(line, column)
    {
    }
}

internal sealed class CaslExitStatement : CaslStatement
{
    public CaslExitStatement(int line, int column)
        : base(line, column)
    {
    }
}

internal sealed class CaslExpressionStatement : CaslStatement
{
    public CaslExpressionStatement(CaslExpression expression, int line, int column)
        : base(line, column)
    {
        Expression = expression;
    }

    public CaslExpression Expression { get; }
}

internal sealed class CaslParser
{
    private readonly List<CaslToken> _tokens;
    private int _index;

    public CaslParser(string source)
    {
        _tokens = new CaslLexer(source ?? string.Empty).Tokenize();
    }

    public CaslBlock ParseProgram()
    {
        var statements = new List<CaslStatement>();
        var line = Current.Line;
        var column = Current.Column;
        while (!Check(CaslTokenType.EndOfFile))
        {
            statements.Add(ParseStatement());
        }

        return new CaslBlock(statements, line, column);
    }

    private CaslStatement ParseStatement()
    {
        if (Match(CaslTokenType.Let))
        {
            var line = Previous.Line;
            var column = Previous.Column;
            var name = Expect(CaslTokenType.Identifier, "let 后面需要变量名").Text;
            Expect(CaslTokenType.Assign, "let 变量后需要 =");
            var value = ParseExpression();
            Expect(CaslTokenType.Semicolon, "语句末尾需要 ;");
            return new CaslLetStatement(name, value, line, column);
        }

        if (Match(CaslTokenType.If))
        {
            return ParseIf(Previous);
        }

        if (Match(CaslTokenType.While))
        {
            var token = Previous;
            Expect(CaslTokenType.LeftParen, "while 后需要 (");
            var condition = ParseExpression();
            Expect(CaslTokenType.RightParen, "while 条件后需要 )");
            var body = ParseBlock();
            return new CaslWhileStatement(condition, body, token.Line, token.Column);
        }

        if (Match(CaslTokenType.Repeat))
        {
            return ParseRepeat(Previous);
        }

        if (Match(CaslTokenType.Break))
        {
            var token = Previous;
            Expect(CaslTokenType.Semicolon, "break 后需要 ;");
            return new CaslBreakStatement(token.Line, token.Column);
        }

        if (Match(CaslTokenType.Continue))
        {
            var token = Previous;
            Expect(CaslTokenType.Semicolon, "continue 后需要 ;");
            return new CaslContinueStatement(token.Line, token.Column);
        }

        if (Match(CaslTokenType.Exit))
        {
            var token = Previous;
            Expect(CaslTokenType.Semicolon, "exit 后需要 ;");
            return new CaslExitStatement(token.Line, token.Column);
        }

        if (Match(CaslTokenType.Semicolon))
        {
            return new CaslEmptyStatement(Previous.Line, Previous.Column);
        }

        if (Check(CaslTokenType.LeftBrace))
        {
            return new CaslBlockStatement(ParseBlock());
        }

        var expression = ParseExpression();
        if (Match(CaslTokenType.Assign))
        {
            if (expression is not (CaslVariableExpression or CaslMemberExpression or CaslIndexExpression))
            {
                throw new CaslParseException("赋值号左侧只能是变量、成员或下标", expression.Line, expression.Column);
            }

            var value = ParseExpression();
            Expect(CaslTokenType.Semicolon, "赋值语句末尾需要 ;");
            return new CaslAssignStatement(expression, value, expression.Line, expression.Column);
        }

        Expect(CaslTokenType.Semicolon, "表达式语句末尾需要 ;");
        return new CaslExpressionStatement(expression, expression.Line, expression.Column);
    }

    private CaslStatement ParseIf(CaslToken ifToken)
    {
        Expect(CaslTokenType.LeftParen, "if 后需要 (");
        var condition = ParseExpression();
        Expect(CaslTokenType.RightParen, "if 条件后需要 )");
        var thenBlock = ParseBlock();
        CaslStatement elseStatement = null;
        if (Match(CaslTokenType.Else))
        {
            if (Match(CaslTokenType.If))
            {
                elseStatement = ParseIf(Previous);
            }
            else
            {
                elseStatement = new CaslBlockStatement(ParseBlock());
            }
        }

        return new CaslIfStatement(condition, thenBlock, elseStatement, ifToken.Line, ifToken.Column);
    }

    private CaslStatement ParseRepeat(CaslToken token)
    {
        var count = ParseExpression();
        string indexName = null;
        if (Match(CaslTokenType.As))
        {
            indexName = Expect(CaslTokenType.Identifier, "as 后面需要循环变量名").Text;
        }

        var body = ParseBlock();
        return new CaslRepeatStatement(count, indexName, body, token.Line, token.Column);
    }

    private CaslBlock ParseBlock()
    {
        var open = Expect(CaslTokenType.LeftBrace, "这里需要 {");
        var statements = new List<CaslStatement>();
        while (!Check(CaslTokenType.RightBrace) && !Check(CaslTokenType.EndOfFile))
        {
            statements.Add(ParseStatement());
        }

        Expect(CaslTokenType.RightBrace, "代码块缺少结束的 }");
        return new CaslBlock(statements, open.Line, open.Column);
    }

    private CaslExpression ParseExpression() => ParseOr();

    private CaslExpression ParseOr()
    {
        var expression = ParseAnd();
        while (Match(CaslTokenType.OrOr, CaslTokenType.Or))
        {
            var token = Previous;
            var right = ParseAnd();
            expression = new CaslBinaryExpression("||", expression, right, token.Line, token.Column);
        }

        return expression;
    }

    private CaslExpression ParseAnd()
    {
        var expression = ParseEquality();
        while (Match(CaslTokenType.AndAnd, CaslTokenType.And))
        {
            var token = Previous;
            var right = ParseEquality();
            expression = new CaslBinaryExpression("&&", expression, right, token.Line, token.Column);
        }

        return expression;
    }

    private CaslExpression ParseEquality()
    {
        var expression = ParseComparison();
        while (Match(CaslTokenType.Equal, CaslTokenType.NotEqual))
        {
            var token = Previous;
            var right = ParseComparison();
            expression = new CaslBinaryExpression(
                token.Type == CaslTokenType.Equal ? "==" : "!=",
                expression,
                right,
                token.Line,
                token.Column);
        }

        return expression;
    }

    private CaslExpression ParseComparison()
    {
        var expression = ParseAdditive();
        while (Match(
                   CaslTokenType.Less,
                   CaslTokenType.LessEqual,
                   CaslTokenType.Greater,
                   CaslTokenType.GreaterEqual))
        {
            var token = Previous;
            var right = ParseAdditive();
            var op = token.Type switch
            {
                CaslTokenType.Less => "<",
                CaslTokenType.LessEqual => "<=",
                CaslTokenType.Greater => ">",
                _ => ">="
            };
            expression = new CaslBinaryExpression(op, expression, right, token.Line, token.Column);
        }

        return expression;
    }

    private CaslExpression ParseAdditive()
    {
        var expression = ParseMultiplicative();
        while (Match(CaslTokenType.Plus, CaslTokenType.Minus))
        {
            var token = Previous;
            var right = ParseMultiplicative();
            expression = new CaslBinaryExpression(
                token.Type == CaslTokenType.Plus ? "+" : "-",
                expression,
                right,
                token.Line,
                token.Column);
        }

        return expression;
    }

    private CaslExpression ParseMultiplicative()
    {
        var expression = ParseUnary();
        while (Match(CaslTokenType.Star, CaslTokenType.Slash, CaslTokenType.Percent))
        {
            var token = Previous;
            var right = ParseUnary();
            var op = token.Type switch
            {
                CaslTokenType.Star => "*",
                CaslTokenType.Slash => "/",
                _ => "%"
            };
            expression = new CaslBinaryExpression(op, expression, right, token.Line, token.Column);
        }

        return expression;
    }

    private CaslExpression ParseUnary()
    {
        if (Match(
                CaslTokenType.Bang,
                CaslTokenType.Not,
                CaslTokenType.Minus,
                CaslTokenType.Plus,
                CaslTokenType.Await))
        {
            var token = Previous;
            var operand = ParseUnary();
            var op = token.Type switch
            {
                CaslTokenType.Bang or CaslTokenType.Not => "!",
                CaslTokenType.Minus => "-",
                CaslTokenType.Await => "await",
                _ => "+"
            };
            return new CaslUnaryExpression(op, operand, token.Line, token.Column);
        }

        return ParsePostfix();
    }

    private CaslExpression ParsePostfix()
    {
        var expression = ParsePrimary();
        while (true)
        {
            if (Match(CaslTokenType.LeftParen))
            {
                var open = Previous;
                if (expression is not CaslVariableExpression variable)
                {
                    throw new CaslParseException("只有函数名后面可以直接跟调用括号", open.Line, open.Column);
                }

                var arguments = new List<CaslExpression>();
                if (!Check(CaslTokenType.RightParen))
                {
                    while (true)
                    {
                        arguments.Add(ParseExpression());
                        if (Match(CaslTokenType.Comma))
                        {
                            if (Check(CaslTokenType.RightParen))
                            {
                                break;
                            }

                            continue;
                        }

                        break;
                    }
                }

                Expect(CaslTokenType.RightParen, "函数调用缺少 )");
                expression = new CaslCallExpression(
                    variable.Name,
                    arguments,
                    variable.Line,
                    variable.Column);
                continue;
            }

            if (Match(CaslTokenType.Dot))
            {
                var dot = Previous;
                var member = Expect(CaslTokenType.Identifier, ". 后面需要属性名");
                expression = new CaslMemberExpression(expression, member.Text, dot.Line, dot.Column);
                continue;
            }

            if (Match(CaslTokenType.LeftBracket))
            {
                var bracket = Previous;
                var index = ParseExpression();
                Expect(CaslTokenType.RightBracket, "下标访问缺少 ]");
                expression = new CaslIndexExpression(expression, index, bracket.Line, bracket.Column);
                continue;
            }

            break;
        }

        return expression;
    }

    private CaslExpression ParsePrimary()
    {
        if (Match(CaslTokenType.Number))
        {
            return new CaslLiteralExpression(Previous.Value, Previous.Line, Previous.Column);
        }

        if (Match(CaslTokenType.String))
        {
            return new CaslLiteralExpression(Previous.Value, Previous.Line, Previous.Column);
        }

        if (Match(CaslTokenType.True))
        {
            return new CaslLiteralExpression(true, Previous.Line, Previous.Column);
        }

        if (Match(CaslTokenType.False))
        {
            return new CaslLiteralExpression(false, Previous.Line, Previous.Column);
        }

        if (Match(CaslTokenType.Null))
        {
            return new CaslLiteralExpression(null, Previous.Line, Previous.Column);
        }

        if (Match(CaslTokenType.Identifier))
        {
            return new CaslVariableExpression(Previous.Text, Previous.Line, Previous.Column);
        }

        if (Match(CaslTokenType.LeftParen))
        {
            var expression = ParseExpression();
            Expect(CaslTokenType.RightParen, "括号表达式缺少 )");
            return expression;
        }

        if (Match(CaslTokenType.LeftBracket))
        {
            return ParseListLiteral(Previous);
        }

        if (Match(CaslTokenType.LeftBrace))
        {
            return ParseMapLiteral(Previous);
        }

        throw new CaslParseException(
            $"这里需要表达式，收到的是「{(Current.Type == CaslTokenType.EndOfFile ? "文件结尾" : Current.Text)}」",
            Current.Line,
            Current.Column);
    }

    private CaslExpression ParseListLiteral(CaslToken open)
    {
        var items = new List<CaslExpression>();
        if (!Check(CaslTokenType.RightBracket))
        {
            while (true)
            {
                items.Add(ParseExpression());
                if (Match(CaslTokenType.Comma))
                {
                    if (Check(CaslTokenType.RightBracket))
                    {
                        break;
                    }

                    continue;
                }

                break;
            }
        }

        Expect(CaslTokenType.RightBracket, "列表缺少 ]");
        return new CaslListExpression(items, open.Line, open.Column);
    }

    private CaslExpression ParseMapLiteral(CaslToken open)
    {
        var entries = new List<KeyValuePair<string, CaslExpression>>();
        if (!Check(CaslTokenType.RightBrace))
        {
            while (true)
            {
                var keyToken = Current;
                string key;
                if (Match(CaslTokenType.Identifier))
                {
                    key = Previous.Text;
                }
                else if (Match(CaslTokenType.String))
                {
                    key = Previous.Text;
                }
                else
                {
                    throw new CaslParseException("映射的键必须是字符串或标识符", keyToken.Line, keyToken.Column);
                }

                Expect(CaslTokenType.Colon, "映射键后需要 :");
                var value = ParseExpression();
                entries.Add(new KeyValuePair<string, CaslExpression>(key, value));
                if (Match(CaslTokenType.Comma))
                {
                    if (Check(CaslTokenType.RightBrace))
                    {
                        break;
                    }

                    continue;
                }

                break;
            }
        }

        Expect(CaslTokenType.RightBrace, "映射缺少 }");
        return new CaslMapExpression(entries, open.Line, open.Column);
    }

    private CaslToken Current => _tokens[Math.Min(_index, _tokens.Count - 1)];

    private CaslToken Previous => _tokens[Math.Max(0, _index - 1)];

    private bool Check(CaslTokenType type) => Current.Type == type;

    private bool Match(params CaslTokenType[] types)
    {
        foreach (var type in types)
        {
            if (Check(type))
            {
                _index++;
                return true;
            }
        }

        return false;
    }

    private CaslToken Expect(CaslTokenType type, string message)
    {
        if (Check(type))
        {
            var token = Current;
            _index++;
            return token;
        }

        throw new CaslParseException(message, Current.Line, Current.Column);
    }
}
