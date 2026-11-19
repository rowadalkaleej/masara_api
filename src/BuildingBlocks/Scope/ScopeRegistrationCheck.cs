using System.Reflection;
using BuildingBlocks.Messaging;

namespace BuildingBlocks.Scope;

/// <summary>
/// Fails fast when a message could bypass the branch scope check: a command or query with a
/// <c>Guid BranchId</c> that is not <see cref="IBranchScoped"/>, or an <see cref="IBranchScoped"/> message
/// with no <see cref="RequiresPermissionAttribute"/>. Run at start-up for every handled message and by an
/// architecture test over every Contracts assembly.
/// </summary>
public static class ScopeRegistrationCheck
{
    public static IReadOnlyList<string> FindProblems(IEnumerable<Type> messageTypes)
    {
        List<string> problems = [];
        foreach (Type type in messageTypes.Distinct())
        {
            bool isScoped = typeof(IBranchScoped).IsAssignableFrom(type);
            bool hasBranchId = type.GetProperty("BranchId", BindingFlags.Public | BindingFlags.Instance)
                ?.PropertyType == typeof(Guid);

            if (hasBranchId && !isScoped)
            {
                problems.Add($"{type.FullName} has a Guid BranchId but does not implement {nameof(IBranchScoped)}.");
            }

            if (isScoped && type.GetCustomAttribute<RequiresPermissionAttribute>() is null)
            {
                problems.Add($"{type.FullName} is {nameof(IBranchScoped)} but has no [RequiresPermission].");
            }
        }

        return problems;
    }

    public static IEnumerable<Type> MessageTypesIn(Assembly assembly) =>
        assembly.GetTypes().Where(static t => t is { IsAbstract: false, IsInterface: false }
            && (typeof(IBaseCommand).IsAssignableFrom(t) || typeof(IBaseQuery).IsAssignableFrom(t)));

    public static void ThrowIfInvalid(IEnumerable<Type> messageTypes)
    {
        IReadOnlyList<string> problems = FindProblems(messageTypes);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                "Branch scope registration is incomplete:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
        }
    }
}
