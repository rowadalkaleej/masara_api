using System.Linq.Expressions;

namespace BuildingBlocks.Pagination;

/// <summary>The order of a list of people that is cut into pages: by the name that the page shows. A list that comes whole is sorted by who shows it. The caller adds the id, so that
/// no page repeats or skips anybody.</summary>
public static class PersonSort
{
    /// <summary>Compares names in memory: a small letter stands with its capital.</summary>
    public static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    private const string NameEn = "nameEn";
    private static readonly string[] BothWays = ["name", "-name", NameEn, $"-{NameEn}"];

    /// <summary>What a query sorts by: the English name, or the other one of who has none, when <paramref name="sort"/> is <c>nameEn</c>. Anything else is the other name.</summary>
    public static Expression<Func<T, string>> Column<T>(string? sort, Expression<Func<T, string>> name, Expression<Func<T, string?>> nameEn)
    {
        if (!Is(sort, NameEn))
        {
            return name;
        }

        Expression ofName = new Replaced(name.Parameters[0], nameEn.Parameters[0]).Visit(name.Body);
        return Expression.Lambda<Func<T, string>>(
            Expression.Condition(Expression.Call(typeof(string), nameof(string.IsNullOrEmpty), null, nameEn.Body), ofName, nameEn.Body), nameEn.Parameters);
    }

    /// <summary>The same for people who are in memory already. Compared with <see cref="Names"/>.</summary>
    public static string Key(string? sort, string name, string? nameEn) => Is(sort, NameEn) && !string.IsNullOrEmpty(nameEn) ? nameEn : name;

    /// <summary>Whether <paramref name="sort"/> is one of a list that can be turned around with a <c>-</c>.</summary>
    public static bool IsEitherWay(string? sort) => BothWays.Any(way => Is(sort, way));

    /// <summary>The order of a list that can be turned around.</summary>
    public static IOrderedQueryable<T> OrderEitherWay<T>(
        this IQueryable<T> people, string? sort, Expression<Func<T, string>> name, Expression<Func<T, string?>> nameEn)
    {
        string? way = sort?.Trim();
        return IsEitherWay(way) && way!.StartsWith('-') ? people.OrderByDescending(Column(way[1..], name, nameEn)) : people.OrderBy(Column(way, name, nameEn));
    }

    private static bool Is(string? sort, string one) => string.Equals(sort?.Trim(), one, StringComparison.OrdinalIgnoreCase);

    private sealed class Replaced(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
