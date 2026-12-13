using System.Reflection;

namespace GalaxyLiveSubtitle.Core;

/// <summary>
/// 내장 기본 모델 매니페스트 리소스 접근자.
/// </summary>
public static class DefaultManifestResource
{
    public const string ResourceName = "GalaxyLiveSubtitle.Core.Resources.default_models_manifest.json";

    public static Stream OpenStream()
    {
        var assembly = typeof(DefaultManifestResource).Assembly;
        return assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' was not found.");
    }

    public static string ReadJson()
    {
        using var stream = OpenStream();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
