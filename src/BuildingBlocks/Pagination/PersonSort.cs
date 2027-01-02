using System.Linq.Expressions;

namespace BuildingBlocks.Pagination;

/// <summary>The order of a list of people that is cut into pages: by the name that the page shows. A list that comes whole is sorted by who shows it. The caller adds the id, so that
/// no page repeats or skips anybody.</summary>
public static class PersonSort
{
    /// <summary>The <c>sort</c> for the English name, or the other one of who has none. Anything else is the order by the other name.</summary>
    public const string NameEn = "nameEn";

    /// <summary>What a query sorts by.</summary>
    public static Expression<Func<T, string>> Column<T>(string? sort, Expression<Func<T, string>> name, Expression<Func<T, string?>> nameEn)
    {
        if (!IsByNameEn(sort))
        {
            return name;
        }

        Expression ofName = new Replaced(name.Parameters[0], nameEn.Parameters[0]).Visit(name.Body);
        return Expression.Lambda<Func<T, string>>(
            Expression.Condition(Expression.Call(typeof(string), nameof(string.IsNullOrEmpty), null, nameEn.Body), ofName, nameEn.Body), nameEn.Parameters);
    }

    /// <summary>The same for people who are in memory already.</summary>
    public static string Key(string? sort, string name, string? nameEn) => IsByNameEn(sort) && !string.IsNullOrEmpty(nameEn) ? nameEn : name;

    private static bool IsByNameEn(string? sort) => string.Equals(sort?.Trim(), NameEn, StringComparison.OrdinalIgnoreCase);

    private sealed class Replaced(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
