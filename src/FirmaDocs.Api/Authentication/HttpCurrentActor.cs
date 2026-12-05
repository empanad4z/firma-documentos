using FirmaDocs.Application.Actors;
using FirmaDocs.Domain.Actors;

namespace FirmaDocs.Api.Authentication;

/// <summary>The actor of the current HTTP request, read from the claims the handler produced.</summary>
internal sealed class HttpCurrentActor(IHttpContextAccessor httpContextAccessor) : ICurrentActor
{
    public Actor? Actor => ActorClaims.Read(httpContextAccessor.HttpContext?.User);

    public Guid? ClientId => ActorClaims.ReadClientId(httpContextAccessor.HttpContext?.User);
}
