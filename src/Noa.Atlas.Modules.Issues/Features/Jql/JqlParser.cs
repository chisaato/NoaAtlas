namespace Noa.Atlas.Modules.Issues.Features.Jql;

public static class JqlParser
{
    private enum TokenKind
    {
        Ident,
        String,
        Number,
        Op,
        LParen,
        RParen,
        Comma,
        Eof
    }

    private sealed record Token(TokenKind Kind, string Text, int Line, int Column);

    private static List<Token> Tokenize(string input)
    {
        var tokens = new List<Token>();
        var i = 0;
        var line = 1;
        var col = 1;

        while (i < input.Length)
        {
            var ch = input[i];
            if (char.IsWhiteSpace(ch))
            {
                if (ch == '\n')
                {
                    line++;
                    col = 1;
                }
                else
                {
                    col++;
                }
                i++;
                continue;
            }

            if (ch == '(') { tokens.Add(new(TokenKind.LParen, "(", line, col)); i++; col++; continue; }
            if (ch == ')') { tokens.Add(new(TokenKind.RParen, ")", line, col)); i++; col++; continue; }
            if (ch == ',') { tokens.Add(new(TokenKind.Comma, ",", line, col)); i++; col++; continue; }

            if (ch is '!' or '>' or '<')
            {
                var startCol = col;
                if (i + 1 < input.Length && input[i + 1] == '=')
                {
                    tokens.Add(new(TokenKind.Op, $"{ch}=", line, startCol));
                    i += 2;
                    col += 2;
                    continue;
                }

                if (ch == '!')
                {
                    throw new JqlParseException("意外的 '!'，请使用 '!=' 或 'NOT'", line, startCol);
                }

                tokens.Add(new(TokenKind.Op, ch.ToString(), line, startCol));
                i++;
                col++;
                continue;
            }

            if (ch is '=' or '~')
            {
                tokens.Add(new(TokenKind.Op, ch.ToString(), line, col));
                i++;
                col++;
                continue;
            }

            if (ch is '"' or '\'')
            {
                var quote = ch;
                var startLine = line;
                var startCol = col;
                i++;
                col++;
                var start = i;
                var closed = false;
                var chars = new List<char>();

                while (i < input.Length)
                {
                    var cur = input[i];
                    if (cur == '\\' && i + 1 < input.Length)
                    {
                        chars.Add(input[i + 1]);
                        i += 2;
                        col += 2;
                        continue;
                    }

                    if (cur == quote)
                    {
                        closed = true;
                        i++;
                        col++;
                        break;
                    }

                    if (cur == '\n')
                    {
                        line++;
                        col = 1;
                    }
                    else
                    {
                        col++;
                    }
                    chars.Add(cur);
                    i++;
                }

                if (!closed)
                {
                    throw new JqlParseException("未闭合的字符串字面量", startLine, startCol);
                }

                tokens.Add(new(TokenKind.String, new string(chars.ToArray()), startLine, startCol));
                _ = start;
                continue;
            }

            if (char.IsDigit(ch) || (ch == '-' && i + 1 < input.Length && char.IsDigit(input[i + 1])))
            {
                var startCol = col;
                var start = i;
                i++;
                col++;
                while (i < input.Length && (char.IsLetterOrDigit(input[i]) || input[i] == '.'))
                {
                    i++;
                    col++;
                }
                var text = input[start..i];
                var isPlainNumber = text.All(c => char.IsDigit(c) || c == '-' || c == '.');
                tokens.Add(new(isPlainNumber ? TokenKind.Number : TokenKind.Ident, text, line, startCol));
                continue;
            }

            if (char.IsLetter(ch) || ch == '_' || ch == '#')
            {
                var startCol = col;
                var start = i;
                i++;
                col++;
                while (i < input.Length && (char.IsLetterOrDigit(input[i]) || input[i] is '_' or '-' or '.'))
                {
                    i++;
                    col++;
                }
                tokens.Add(new(TokenKind.Ident, input[start..i], line, startCol));
                continue;
            }

            throw new JqlParseException($"非法字符 '{ch}'", line, col);
        }

        tokens.Add(new(TokenKind.Eof, string.Empty, line, col));
        return tokens;
    }

    public static JqlExpr? Parse(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        var tokens = Tokenize(query);
        var pos = 0;

        Token Peek(int offset = 0) => pos + offset < tokens.Count ? tokens[pos + offset] : tokens[^1];
        Token Consume() => tokens[pos++];
        bool MatchKeyword(string kw) =>
            Peek().Kind == TokenKind.Ident && Peek().Text.Equals(kw, StringComparison.OrdinalIgnoreCase);

        JqlExpr ParseOr()
        {
            var left = ParseAnd();
            while (MatchKeyword("OR"))
            {
                Consume();
                var right = ParseAnd();
                left = new JqlOrExpr(left, right);
            }
            return left;
        }

        JqlExpr ParseAnd()
        {
            var left = ParseNot();
            while (MatchKeyword("AND"))
            {
                Consume();
                var right = ParseNot();
                left = new JqlAndExpr(left, right);
            }
            return left;
        }

        JqlExpr ParseNot()
        {
            if (MatchKeyword("NOT"))
            {
                Consume();
                return new JqlNotExpr(ParseNot());
            }
            return ParsePrimary();
        }

        JqlExpr ParsePrimary()
        {
            if (Peek().Kind == TokenKind.LParen)
            {
                Consume();
                var inner = ParseOr();
                if (Peek().Kind != TokenKind.RParen)
                {
                    throw new JqlParseException("缺少右括号 ')'", Peek().Line, Peek().Column);
                }
                Consume();
                return inner;
            }

            var ident = Peek();
            if (ident.Kind != TokenKind.Ident)
            {
                throw new JqlParseException($"期望字段名或函数名，实际为 '{ident.Text}'", ident.Line, ident.Column);
            }
            Consume();

            // 函数谓词，例如 isReady() / inSubtree("CORE")
            if (Peek().Kind == TokenKind.LParen)
            {
                var args = ParseFuncArgs();
                return new JqlFunctionPredicateExpr(ident.Text, args, ident.Line, ident.Column);
            }

            // IS [NOT] EMPTY / NULL
            if (MatchKeyword("IS"))
            {
                Consume();
                var negated = false;
                if (MatchKeyword("NOT"))
                {
                    negated = true;
                    Consume();
                }

                if (!MatchKeyword("EMPTY") && !MatchKeyword("NULL"))
                {
                    throw new JqlParseException("IS 后仅支持 EMPTY 或 NULL", Peek().Line, Peek().Column);
                }
                Consume();
                return new JqlIsEmptyExpr(ident.Text, negated, ident.Line, ident.Column);
            }

            // [NOT] IN (...)
            var inNegated = false;
            if (MatchKeyword("NOT"))
            {
                inNegated = true;
                Consume();
            }

            if (MatchKeyword("IN"))
            {
                Consume();
                if (Peek().Kind != TokenKind.LParen)
                {
                    throw new JqlParseException("IN 后需要 '('", Peek().Line, Peek().Column);
                }
                Consume();
                var vals = new List<JqlValue>();
                if (Peek().Kind != TokenKind.RParen)
                {
                    vals.Add(ParseValue());
                    while (Peek().Kind == TokenKind.Comma)
                    {
                        Consume();
                        vals.Add(ParseValue());
                    }
                }
                if (Peek().Kind != TokenKind.RParen)
                {
                    throw new JqlParseException("IN 列表缺少 ')'", Peek().Line, Peek().Column);
                }
                Consume();
                return new JqlInExpr(ident.Text, inNegated, vals, ident.Line, ident.Column);
            }

            if (inNegated)
            {
                throw new JqlParseException("字段后出现孤立的 NOT，仅支持 NOT IN 或前置 NOT (...)", Peek().Line, Peek().Column);
            }

            if (Peek().Kind != TokenKind.Op)
            {
                throw new JqlParseException(
                    $"字段 '{ident.Text}' 后期望比较操作符 (=, !=, >, >=, <, <=, ~, IN, IS EMPTY)",
                    Peek().Line, Peek().Column);
            }

            var op = Consume().Text;
            var val = ParseValue();
            return new JqlCompareExpr(ident.Text, op, val, ident.Line, ident.Column);
        }

        IReadOnlyList<string> ParseFuncArgs()
        {
            Consume(); // '('
            var args = new List<string>();
            if (Peek().Kind != TokenKind.RParen)
            {
                args.Add(ParseRawArg());
                while (Peek().Kind == TokenKind.Comma)
                {
                    Consume();
                    args.Add(ParseRawArg());
                }
            }
            if (Peek().Kind != TokenKind.RParen)
            {
                throw new JqlParseException("函数参数缺少 ')'", Peek().Line, Peek().Column);
            }
            Consume();
            return args;
        }

        string ParseRawArg()
        {
            var t = Peek();
            if (t.Kind is TokenKind.String or TokenKind.Number or TokenKind.Ident)
            {
                Consume();
                return t.Text;
            }
            throw new JqlParseException($"非法的函数参数 '{t.Text}'", t.Line, t.Column);
        }

        JqlValue ParseValue()
        {
            var t = Peek();
            if (t.Kind == TokenKind.String)
            {
                Consume();
                return new JqlLiteralValue(t.Text, false);
            }
            if (t.Kind == TokenKind.Number)
            {
                Consume();
                return new JqlLiteralValue(t.Text, true);
            }
            if (t.Kind == TokenKind.Ident)
            {
                Consume();
                if (Peek().Kind == TokenKind.LParen)
                {
                    var args = ParseFuncArgs();
                    return new JqlFunctionValue(t.Text, args, t.Line, t.Column);
                }
                return new JqlLiteralValue(t.Text, false);
            }

            throw new JqlParseException($"期望字面量或函数调用，实际为 '{t.Text}'", t.Line, t.Column);
        }

        var root = ParseOr();
        if (Peek().Kind != TokenKind.Eof)
        {
            throw new JqlParseException($"多余的语法片段 '{Peek().Text}'", Peek().Line, Peek().Column);
        }

        return root;
    }
}
