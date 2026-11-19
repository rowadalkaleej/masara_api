using System.Security.Claims;
using BuildingBlocks.Scope;
using BuildingBlocks.Web.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingBlocks.UnitTests;

public class ScopedPermissionAuthorizationHandlerTests
{
    private static readonly Guid Riyadh = Guid.CreateVersion7();

    [Fact]
    public async Task PermissionHeldInTheActiveScope_Succeeds()
    {
        AuthorizationHandlerContext context = Context(new HasPermissionAttribute("identity.users.view"), authenticated: true,
            new FakeScope((Riyadh, "identity.users.view")));

        await new ScopedPermissionAuthorizationHandler().HandleAsync(context);

        Assert.True(context.HasSucceeded);
    }

    [Fact]
    public async Task PermissionNotHeld_DoesNotSucceed()
    {
        AuthorizationHandlerContext context = Context(new HasPermissionAttribute("identity.users.create"), authenticated: true,
            new FakeScope((Riyadh, "identity.users.view")));

        await new ScopedPermissionAuthorizationHandler().HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task Anonymous_NeverSucceeds_EvenIfTheScopeWouldGrantIt()
    {
        AuthorizationHandlerContext context = Context(new HasPermissionAttribute("identity.users.view"), authenticated: false,
            new FakeScope((Riyadh, "identity.users.view")));

        await new ScopedPermissionAuthorizationHandler().HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task AnyOf_SucceedsWhenOneIsHeld()
    {
        AuthorizationHandlerContext context = Context(
            new HasAnyPermissionAttribute("identity.users.update", "identity.users.view"), authenticated: true,
            new FakeScope((Riyadh, "identity.users.view")));

        await new ScopedAnyPermissionAuthorizationHandler().HandleAsync(context);

        Assert.True(context.HasSucceeded);
    }

    private static AuthorizationHandlerContext Context(IAuthorizationRequirement requirement, bool authenticated, IScopeContext scope)
    {
        ServiceCollection services = new();
        services.AddSingleton(scope);
        DefaultHttpContext http = new() { RequestServices = services.BuildServiceProvider() };
        ClaimsPrincipal user = new(authenticated
            ? new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString())], authenticationType: "Bearer")
            : new ClaimsIdentity());
        return new AuthorizationHandlerContext([requirement], user, http);
    }
}
