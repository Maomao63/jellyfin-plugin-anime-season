namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>
/// A remote service failed. The message is safe to show and to log: no keys, no addresses.
/// </summary>
public class ServiceException : Exception
{
    public ServiceException(string message, int? status = null, Exception? inner = null)
        : base(message, inner)
    {
        Status = status;
    }

    /// <summary>Gets the HTTP status, if the service answered at all.</summary>
    public int? Status { get; }
}
