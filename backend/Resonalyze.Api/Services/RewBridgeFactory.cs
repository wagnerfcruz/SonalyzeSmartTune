using Resonalyze.Tuning.Import.Rew;

namespace Resonalyze.Api.Services;

/// <summary>
/// Creates the bridge the REW endpoints talk through. The running application uses the platform's sockets; the tests hand
/// the endpoints a bridge over a stub handler, so the HTTP contract is exercised without a REW installed.
/// </summary>
public interface IRewBridgeFactory
{
    /// <summary>A bridge to the REW at <paramref name="endpoint"/>.</summary>
    RewApiBridge Create(RewApiEndpoint endpoint);
}

/// <summary>The production factory: a bridge over the platform's sockets.</summary>
public sealed class RewBridgeFactory : IRewBridgeFactory
{
    /// <inheritdoc />
    public RewApiBridge Create(RewApiEndpoint endpoint) => new(new RewApiOptions(endpoint));
}
