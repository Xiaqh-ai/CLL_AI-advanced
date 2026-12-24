using System.Globalization;
using System.Text;

namespace AIIsland.Agent.Automation;

/// <summary>CASL 脚本的语法或运行时错误，带源码位置。</summary>
public class CaslScriptException : Exception
{
    public CaslScriptException(string message, int line = 0, int column = 0)
        : base(line > 0 ? $"第 {line} 行第 {column} 列：{message}" : message)
    {
        Line = line;
        Column = column;
    }

    public int Line { get; }

    public int Column { get; }
}

/// <summary>CASL 词法或语法错误。</summary>
public sealed class CaslParseException : CaslScriptException
{
    public CaslParseException(string message, int line, int column)
        : base(message, line, column)
    {
    }
}

/// <summary>CASL 解释阶段的错误。</summary>
public sealed class CaslRuntimeException : CaslScriptException
{
    public CaslRuntimeException(string message, int line = 0, int column = 0)
        : base(message, line, column)
    {
    }
}

internal enum CaslTokenType
{
    EndOfFile,
    Identifier,
    Number,
    String,
    Let,
    If,
    Else,
    While,
    Repeat,
    As,
    Break,
    Continue,
    Exit,
    Await,
    True,
    False,
    Null,
    And,
    Or,
    Not,
    LeftParen,
    RightParen,
    LeftBrace,
    RightBrace,
    LeftBracket,
    RightBracket,
    Comma,
    Dot,
    Colon,
    Semicolon,
    Plus,
    Minus,
    Star,
    Slash,
    Percent,
    Assign,
    Equal,
    NotEqual,
    Less,
    LessEqual,
    Greater,
    GreaterEqual,
    AndAnd,
    OrOr,
    Bang
}

internal sealed record CaslToken(CaslTokenType Type, string Text, object Value, int Line, int Column)
{
    public override string ToString() => Text;
}

internal sealed class CaslLexer
{
    private readonly string _source;
    private int _index;
    private int _line = 1;
    private int _column = 1;

    public CaslLexer(string source)
    {
        _source = source ?? string.Empty;
    }

    public List<CaslToken> Tokenize()
    {
        var result = new List<CaslToken>();
        while (true)
        {
            SkipWhitespaceAndComments();
            if (_index >= _source.Length)
            {
                result.Add(new CaslToken(CaslTokenType.EndOfFile, string.Empty, null, _line, _column));
                return result;
            }

            var startLine = _line;
            var startColumn = _column;
            var ch = _source[_index];

            if (char.IsLetter(ch) || ch == '_')
            {
                var text = ReadIdentifier();
                result.Add(new CaslToken(KeywordOrIdentifier(text), text, null, startLine, startColumn));
                continue;
            }

            if (char.IsDigit(ch) || (ch == '.' && Peek(1) is { } next && char.IsDigit(next)))
            {
                var text = ReadNumber();
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
                    double.IsNaN(number) || double.IsInfinity(number))
                {
                    throw new CaslParseException($"无效的数字「{text}」", startLine, startColumn);
                }

                result.Add(new CaslToken(CaslTokenType.Number, text, number, startLine, startColumn));
                continue;
            }

            if (ch is '"' or '\'')
            {
                var text = ReadString(ch);
                result.Add(new CaslToken(CaslTokenType.String, text, text, startLine, startColumn));
                continue;
            }

            var (type, width) = ReadPunctuation(startLine, startColumn);
            result.Add(new CaslToken(type, _source.Substring(_index, width), null, startLine, startColumn));
            Advance(width);
        }
    }

    private (CaslTokenType Type, int Width) ReadPunctuation(int line, int column)
    {
        var ch = _source[_index];
        var next = _index + 1 < _source.Length ? _source[_index + 1] : '\0';
        switch (ch)
        {
            case '<':
                if (next == '=') return (CaslTokenType.LessEqual, 2);
                return (CaslTokenType.Less, 1);
            case '>':
                if (next == '=') return (CaslTokenType.GreaterEqual, 2);
                return (CaslTokenType.Greater, 1);
            case '=':
                if (next == '=' && _index + 2 < _source.Length && _source[_index + 2] == '=') return (CaslTokenType.Equal, 3);
                if (next == '=') return (CaslTokenType.Equal, 2);
                return (CaslTokenType.Assign, 1);
            case '!':
                if (next == '=' && _index + 2 < _source.Length && _source[_index + 2] == '=') return (CaslTokenType.NotEqual, 3);
                if (next == '=') return (CaslTokenType.NotEqual, 2);
                return (CaslTokenType.Bang, 1);
            case '&' when next == '&':
                return (CaslTokenType.AndAnd, 2);
            case '|' when next == '|':
                return (CaslTokenType.OrOr, 2);
            case '+': return (CaslTokenType.Plus, 1);
            case '-': return (CaslTokenType.Minus, 1);
            case '*': return (CaslTokenType.Star, 1);
            case '/': return (CaslTokenType.Slash, 1);
            case '%': return (CaslTokenType.Percent, 1);
            case '(': return (CaslTokenType.LeftParen, 1);
            case ')': return (CaslTokenType.RightParen, 1);
            case '{': return (CaslTokenType.LeftBrace, 1);
            case '}': return (CaslTokenType.RightBrace, 1);
            case '[': return (CaslTokenType.LeftBracket, 1);
            case ']': return (CaslTokenType.RightBracket, 1);
            case ',': return (CaslTokenType.Comma, 1);
            case '.': return (CaslTokenType.Dot, 1);
            case ':': return (CaslTokenType.Colon, 1);
            case ';': return (CaslTokenType.Semicolon, 1);
            default:
                throw new CaslParseException($"无法识别的字符「{ch}」", line, column);
        }
    }

    private void SkipWhitespaceAndComments()
    {
        while (_index < _source.Length)
        {
            var ch = _source[_index];
            if (char.IsWhiteSpace(ch))
            {
                Advance(1);
                continue;
            }

            if (ch == '#' ||
                (ch == '/' && Peek(1) == '/'))
            {
                while (_index < _source.Length && _source[_index] != '\n')
                {
                    Advance(1);
                }

                continue;
            }

            if (ch == '/' && Peek(1) == '*')
            {
                var line = _line;
                var column = _column;
                Advance(2);
                var closed = false;
                while (_index < _source.Length)
                {
                    if (_source[_index] == '*' && Peek(1) == '/')
                    {
                        Advance(2);
                        closed = true;
                        break;
                    }

                    Advance(1);
                }

                if (!closed)
                {
                    throw new CaslParseException("块注释没有结束标记 */", line, column);
                }

                continue;
            }

            break;
        }
    }

    private string ReadIdentifier()
    {
        var start = _index;
        while (_index < _source.Length)
        {
            var ch = _source[_index];
            if (!char.IsLetterOrDigit(ch) && ch != '_')
            {
                break;
            }

            Advance(1);
        }

        return _source.Substring(start, _index - start);
    }

    private string ReadNumber()
    {
        var start = _index;
        while (_index < _source.Length && char.IsDigit(_source[_index]))
        {
            Advance(1);
        }

        if (_index < _source.Length && _source[_index] == '.' && Peek(1) is { } afterDot && char.IsDigit(afterDot))
        {
            Advance(1);
            while (_index < _source.Length && char.IsDigit(_source[_index]))
            {
                Advance(1);
            }
        }

        if (_index < _source.Length && (_source[_index] == 'e' || _source[_index] == 'E'))
        {
            var next = Peek(1);
            var cursor = _index + 1;
            if (next is '+' or '-')
            {
                cursor++;
            }

            var hasDigit = cursor < _source.Length && char.IsDigit(_source[cursor]);
            if (hasDigit)
            {
                Advance(Math.Min(_source.Length, cursor) - _index + 1);
                while (_index < _source.Length && char.IsDigit(_source[_index]))
                {
                    Advance(1);
                }
            }
        }

        return _source.Substring(start, _index - start);
    }

    private string ReadString(char quote)
    {
        var line = _line;
        var column = _column;
        Advance(1);
        var builder = new StringBuilder();

        while (_index < _source.Length)
        {
            var ch = _source[_index];
            if (ch == quote)
            {
                Advance(1);
                return builder.ToString();
            }

            if (ch == '\n' || ch == '\r')
            {
                throw new CaslParseException("字符串不能直接换行，请使用 \\n 或 \\r", line, column);
            }

            if (ch == '\\')
            {
                Advance(1);
                if (_index >= _source.Length)
                {
                    throw new CaslParseException("字符串转义不完整", _line, _column);
                }

                var escape = _source[_index];
                switch (escape)
                {
                    case 'n': builder.Append('\n'); break;
                    case 'r': builder.Append('\r'); break;
                    case 't': builder.Append('\t'); break;
                    case '\\': builder.Append('\\'); break;
                    case '"': builder.Append('"'); break;
                    case '\'': builder.Append('\''); break;
                    case 'u':
                        if (_index + 4 >= _source.Length)
                        {
                            throw new CaslParseException("\\u 转义需要 4 位十六进制数", _line, _column);
                        }

                        var hex = _source.Substring(_index + 1, 4);
                        if (!ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                        {
                            throw new CaslParseException("\\u 转义格式无效", _line, _column);
                        }

                        builder.Append((char)code);
                        Advance(1);
                        Advance(4);
                        continue;
                    default:
                        throw new CaslParseException($"不支持的转义「\\{escape}」", _line, _column);
                }

                Advance(1);
                continue;
            }

            builder.Append(ch);
            Advance(1);
        }

        throw new CaslParseException("字符串没有结束引号", line, column);
    }

    private char? Peek(int offset)
    {
        var index = _index + offset;
        return index >= 0 && index < _source.Length ? _source[index] : null;
    }

    private void Advance(int count)
    {
        for (var i = 0; i < count && _index < _source.Length; i++)
        {
            var ch = _source[_index++];
            if (ch == '\n')
            {
                _line++;
                _column = 1;
            }
            else
            {
                _column++;
            }
        }
    }

    private static CaslTokenType KeywordOrIdentifier(string text)
    {
        return text switch
        {
            "let" or "const" or "var" => CaslTokenType.Let,
            "if" => CaslTokenType.If,
            "else" => CaslTokenType.Else,
            "while" => CaslTokenType.While,
            "repeat" => CaslTokenType.Repeat,
            "as" => CaslTokenType.As,
            "break" => CaslTokenType.Break,
            "continue" => CaslTokenType.Continue,
            "exit" => CaslTokenType.Exit,
            "await" => CaslTokenType.Await,
            "true" => CaslTokenType.True,
            "false" => CaslTokenType.False,
            "null" => CaslTokenType.Null,
            "and" => CaslTokenType.And,
            "or" => CaslTokenType.Or,
            "not" => CaslTokenType.Not,
            _ => CaslTokenType.Identifier
        };
    }
}
