namespace Noa.Atlas.Modules.Issues.Features.Jql;

public sealed class JqlParseException(string message, int line, int column)
    : Exception($"{message} (line {line}, col {column})")
{
    public int Line { get; } = line;
    public int Column { get; } = column;
}

public abstract record JqlExpr;
public sealed record JqlOrExpr(JqlExpr Left, JqlExpr Right) : JqlExpr;
public sealed record JqlAndExpr(JqlExpr Left, JqlExpr Right) : JqlExpr;
public sealed record JqlNotExpr(JqlExpr Inner) : JqlExpr;
public sealed record JqlIsEmptyExpr(string Field, bool Negated, int Line, int Column) : JqlExpr;
public sealed record JqlCompareExpr(string Field, string Operator, JqlValue Value, int Line, int Column) : JqlExpr;
public sealed record JqlInExpr(string Field, bool Negated, IReadOnlyList<JqlValue> Values, int Line, int Column) : JqlExpr;
public sealed record JqlFunctionPredicateExpr(string Name, IReadOnlyList<string> Args, int Line, int Column) : JqlExpr;

public abstract record JqlValue;
public sealed record JqlLiteralValue(string Raw, bool IsNumber) : JqlValue;
public sealed record JqlFunctionValue(string Name, IReadOnlyList<string> Args, int Line, int Column) : JqlValue;
