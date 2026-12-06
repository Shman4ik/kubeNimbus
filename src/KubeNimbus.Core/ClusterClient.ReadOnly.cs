namespace KubeNimbus.Core;

/// <summary>
/// The read-only switch's second half (#464, docs/engineering/read-only-contexts.md). The UI
/// disables every changing action on a read-only context; this refuses the request itself, so
/// a command that forgets the check, or one added later without it, still cannot write.
/// </summary>
public sealed partial class ClusterClient
{
    private volatile bool _isReadOnly;

    /// <summary>
    /// Whether this connection refuses every request that could change the cluster. Set by the
    /// app from <c>AppSettings.ReadOnlyContexts</c> when the tab connects and whenever the user
    /// flips the switch; it holds for the life of the object, across a credential refresh,
    /// because it lives here rather than on the generated client a refresh replaces.
    /// </summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        set => _isReadOnly = value;
    }

    /// <summary>
    /// The POSTs that ask the API server a question and create nothing: a review object is
    /// evaluated and returned, never persisted. Who am I (<c>selfsubjectreviews</c>), what may
    /// I do (<c>selfsubjectrulesreviews</c>, <c>selfsubjectaccessreviews</c>) and who can
    /// (<c>subjectaccessreviews</c>). Matched on the last path segment, the resource, with the
    /// group in front of it, so a CRD that happens to share the plural is not let through.
    /// </summary>
    private static readonly string[] ReviewResources =
    [
        "authentication.k8s.io/v1/selfsubjectreviews",
        "authentication.k8s.io/v1beta1/selfsubjectreviews",
        "authentication.k8s.io/v1alpha1/selfsubjectreviews",
        "authorization.k8s.io/v1/selfsubjectrulesreviews",
        "authorization.k8s.io/v1/selfsubjectaccessreviews",
        "authorization.k8s.io/v1/subjectaccessreviews",
    ];

    /// <summary>
    /// Whether a request with this verb and path only reads. GET and HEAD read; a POST to one
    /// of the <see cref="ReviewResources"/> reads; everything else (POST, PUT, PATCH, DELETE,
    /// a dry run included, since it is still the write path) is a write. A deny-by-default
    /// list on purpose: a verb nobody thought of is refused rather than let through.
    /// </summary>
    internal static bool IsReadRequest(HttpMethod method, string relativePath)
    {
        if (method == HttpMethod.Get || method == HttpMethod.Head)
        {
            return true;
        }

        if (method != HttpMethod.Post)
        {
            return false;
        }

        var path = relativePath;
        var query = path.IndexOf('?', StringComparison.Ordinal);
        if (query >= 0)
        {
            path = path[..query];
        }

        path = path.Trim('/');
        foreach (var review in ReviewResources)
        {
            if (string.Equals(path, "apis/" + review, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Throws <see cref="ReadOnlyClusterException"/> when this connection is read-only and the request writes.</summary>
    private void EnsureMayWrite(HttpMethod method, string relativePath)
    {
        if (_isReadOnly && !IsReadRequest(method, relativePath))
        {
            throw new ReadOnlyClusterException(Context.Name);
        }
    }

    /// <summary>
    /// Throws <see cref="ReadOnlyClusterException"/> when this connection is read-only. For the
    /// WebSocket paths that do not go through <see cref="SendRequestAsync"/>: exec, whose
    /// shell can change anything the container can reach.
    /// </summary>
    private void EnsureMayWrite()
    {
        if (_isReadOnly)
        {
            throw new ReadOnlyClusterException(Context.Name);
        }
    }
}

/// <summary>
/// A request that would change the cluster, refused before it was sent because the user has
/// made this context read-only in kubeNimbus. Nothing reached the API server.
/// </summary>
public sealed class ReadOnlyClusterException : InvalidOperationException
{
    public ReadOnlyClusterException(string contextName)
        : base($"{contextName} is read-only in kubeNimbus, so nothing was sent. Allow changes on this cluster from its tab's menu or the palette.")
    {
        ContextName = contextName;
    }

    /// <summary>The kubeconfig context the refusal was for.</summary>
    public string ContextName { get; }
}
