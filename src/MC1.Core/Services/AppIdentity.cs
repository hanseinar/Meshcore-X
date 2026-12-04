namespace MC1.Core.Services;

/// <summary>
/// Name and per-user folder of this build. Test builds of the HES fork are compiled with the
/// HES_VARIANT symbol (MSBuild property <c>HesVariant=true</c>) so they keep their own data,
/// single-instance lock and start-up entry, and can be installed next to the regular app.
/// </summary>
public static class AppIdentity
{
#if HES_VARIANT
    public const bool IsVariant = true;
    public const string DisplayName = "MeshCore-X HES";
    public const string FolderName = "MeshCore-X-HES";
    public const string SingleInstanceName = "MeshCoreX.HES.SingleInstance";
#else
    public const bool IsVariant = false;
    public const string DisplayName = "MeshCore";
    public const string FolderName = "MeshCore";
    public const string SingleInstanceName = "MeshCoreOne.Windows.SingleInstance";
#endif

    /// <summary>Puts this build's name in place of "MeshCore" at the start of a text.</summary>
    public static string Brand(string text) =>
        IsVariant && text.StartsWith("MeshCore", StringComparison.Ordinal) ? DisplayName + text["MeshCore".Length..] : text;
}
