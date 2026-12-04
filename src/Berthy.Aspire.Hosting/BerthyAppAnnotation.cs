using Aspire.Hosting.ApplicationModel;

namespace Berthy.Aspire.Hosting;

/// <summary>How one Aspire resource becomes a Berthy app.</summary>
public sealed class BerthyAppAnnotation : IResourceAnnotation
{
    /// <summary>The role name of an image app. Default: <c>web</c> with an HTTP endpoint, <c>worker</c> without.</summary>
    public string? Role { get; set; }

    /// <summary>Callbacks that change the generated app.</summary>
    internal List<Action<BerthyApp>> Callbacks { get; } = [];
}
