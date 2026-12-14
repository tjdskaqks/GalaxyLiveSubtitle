using System.Text.RegularExpressions;
using Xunit;

namespace GalaxyLiveSubtitle.Tests.Platform;

/// <summary>
/// Static regression guardrails locking down the v1.4.1/v1.4.2 Android startup crash root causes:
/// 1) Calling Window.InsetsController before SetContentView() triggers PhoneWindow.getInsetsController() NPE on null DecorView.
/// 2) C# primary constructors on Java.Lang.Object subclasses omit the mandatory (IntPtr, JniHandleOwnership) JNI peer constructor.
/// 3) Unretained View.IOnApplyWindowInsetsListener instances can be detached/GC-collected prematurely.
/// </summary>
public sealed partial class AndroidStartupSafetyTests
{
    [GeneratedRegex(@"class\s+(?<name>[A-Za-z0-9_]+)\s*(?<primary>\([^)]*\))?\s*:\s*(?<base>[^\r\n{]+)")]
    private static partial Regex ClassDeclarationRegex();

    [GeneratedRegex(@"\(\s*(?:System\.)?IntPtr\s+\w+\s*,\s*(?:Android\.Runtime\.)?JniHandleOwnership\s+\w+\s*\)\s*:\s*base\s*\(")]
    private static partial Regex JniPeerConstructorRegex();

    [Fact]
    public void SettingsActivity_OnCreate_CallsBuildUiBeforeConfigureDarkSystemBars()
    {
        var settingsPath = Path.Combine(LocateRepoRoot(), "src", "GalaxyLiveSubtitle.Android", "Activities", "SettingsActivity.cs");
        var source = File.ReadAllText(settingsPath);

        var onCreateStart = source.IndexOf("protected override void OnCreate(", StringComparison.Ordinal);
        Assert.True(onCreateStart >= 0, "Could not locate SettingsActivity.OnCreate.");
        var onResumeStart = source.IndexOf("protected override void OnResume(", onCreateStart, StringComparison.Ordinal);
        Assert.True(onResumeStart > onCreateStart, "Could not locate SettingsActivity.OnResume.");

        var onCreateBody = source[onCreateStart..onResumeStart];
        var buildUiIndex = onCreateBody.IndexOf("BuildUi();", StringComparison.Ordinal);
        var configureBarsIndex = onCreateBody.IndexOf("ConfigureDarkSystemBars();", StringComparison.Ordinal);

        Assert.True(buildUiIndex >= 0, "SettingsActivity.OnCreate must call BuildUi().");
        Assert.True(configureBarsIndex >= 0, "SettingsActivity.OnCreate must call ConfigureDarkSystemBars().");
        Assert.True(
            buildUiIndex < configureBarsIndex,
            "BuildUi() (which calls SetContentView) MUST run before ConfigureDarkSystemBars() so Window.InsetsController never touches a null DecorView.");

        var buildUiStart = source.IndexOf("private void BuildUi()", StringComparison.Ordinal);
        Assert.True(buildUiStart >= 0, "Could not locate SettingsActivity.BuildUi.");
        var applyInsetsStart = source.IndexOf("private void ApplySystemBarInsets(", buildUiStart, StringComparison.Ordinal);
        Assert.True(applyInsetsStart > buildUiStart, "Could not locate SettingsActivity.ApplySystemBarInsets.");

        var buildUiBody = source[buildUiStart..applyInsetsStart];
        var setContentIdx = buildUiBody.IndexOf("SetContentView(", StringComparison.Ordinal);
        var setListenerIdx = buildUiBody.IndexOf("SetOnApplyWindowInsetsListener(", StringComparison.Ordinal);

        Assert.True(setContentIdx >= 0, "BuildUi must call SetContentView.");
        Assert.True(setListenerIdx >= 0, "BuildUi must attach a WindowInsets listener.");
        Assert.True(
            setContentIdx < setListenerIdx,
            "SetContentView(_shellRoot) MUST execute before SetOnApplyWindowInsetsListener().");
    }

    [Fact]
    public void AndroidJavaObjectSubclasses_DeclareExplicitJniPeerConstructor_AndAvoidPrimaryConstructors()
    {
        var androidDir = Path.Combine(LocateRepoRoot(), "src", "GalaxyLiveSubtitle.Android");
        var csFiles = Directory.GetFiles(androidDir, "*.cs", SearchOption.AllDirectories);
        Assert.NotEmpty(csFiles);

        var checkedClasses = new List<string>();
        var violations = new List<string>();

        foreach (var file in csFiles)
        {
            var text = File.ReadAllText(file);
            var matches = ClassDeclarationRegex().Matches(text);
            foreach (Match match in matches)
            {
                var baseClause = match.Groups["base"].Value;
                var isJavaPeerSubclass =
                    baseClause.Contains("Java.Lang.Object", StringComparison.Ordinal) ||
                    baseClause.Contains("TextView", StringComparison.Ordinal) ||
                    baseClause.Contains("BroadcastReceiver", StringComparison.Ordinal) ||
                    baseClause.Contains("MediaProjection.Callback", StringComparison.Ordinal);

                if (!isJavaPeerSubclass)
                {
                    continue;
                }

                var className = match.Groups["name"].Value;
                checkedClasses.Add(className);

                if (match.Groups["primary"].Success)
                {
                    violations.Add($"{Path.GetFileName(file)}: '{className}' uses a C# primary constructor on a Java.Lang.Object subclass.");
                }

                // Extract class body slice starting from the declaration
                var bodySlice = ExtractClassSlice(text, match.Index);
                if (!JniPeerConstructorRegex().IsMatch(bodySlice))
                {
                    violations.Add($"{Path.GetFileName(file)}: '{className}' is missing an explicit (IntPtr, JniHandleOwnership) : base(...) JNI peer constructor.");
                }
            }
        }

        Assert.True(checkedClasses.Count >= 5, $"Expected at least 5 Java.Lang.Object subclasses, found {checkedClasses.Count}.");
        Assert.True(violations.Count == 0, "Android JNI peer safety violations:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void SettingsActivity_RetainsAndDetachesWindowInsetsListener()
    {
        var settingsPath = Path.Combine(LocateRepoRoot(), "src", "GalaxyLiveSubtitle.Android", "Activities", "SettingsActivity.cs");
        var source = File.ReadAllText(settingsPath);

        Assert.Contains("private ShellWindowInsetsListener? _windowInsetsListener;", source, StringComparison.Ordinal);
        Assert.Contains("_windowInsetsListener = new ShellWindowInsetsListener(this);", source, StringComparison.Ordinal);
        Assert.Contains("SetOnApplyWindowInsetsListener(_windowInsetsListener)", source, StringComparison.Ordinal);

        var onDestroyStart = source.IndexOf("protected override void OnDestroy()", StringComparison.Ordinal);
        Assert.True(onDestroyStart >= 0, "Could not locate SettingsActivity.OnDestroy.");
        var onDestroyEnd = source.IndexOf("protected override void OnActivityResult(", onDestroyStart, StringComparison.Ordinal);
        Assert.True(onDestroyEnd > onDestroyStart, "Could not locate OnActivityResult after OnDestroy.");

        var onDestroyBody = source[onDestroyStart..onDestroyEnd];
        Assert.Contains("SetOnApplyWindowInsetsListener(null)", onDestroyBody, StringComparison.Ordinal);
    }

    private static string ExtractClassSlice(string source, int declarationIndex)
    {
        var braceStart = source.IndexOf('{', declarationIndex);
        if (braceStart < 0)
        {
            return source[declarationIndex..];
        }

        var depth = 0;
        for (var i = braceStart; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
            }
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return source[declarationIndex..(i + 1)];
                }
            }
        }

        return source[declarationIndex..];
    }

    private static string LocateRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "GalaxyLiveSubtitle.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate GalaxyLiveSubtitle.sln above test output directory.");
    }
}
