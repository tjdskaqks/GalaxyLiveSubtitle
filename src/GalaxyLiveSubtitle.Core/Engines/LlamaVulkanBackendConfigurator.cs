using LLama.Native;

namespace GalaxyLiveSubtitle.Core.Engines;

public sealed record LlamaBackendProbeResult(
    bool VulkanConfigured,
    int EffectiveGpuLayerCount,
    string? CustomLibraryPath,
    string Reason);

/// <summary>
/// Safely probes and configures LLamaSharp native backend selection:
/// prioritizes Vulkan GPU acceleration (including optional custom <c>libllama_vulkan.so</c>),
/// handles already-loaded native state without throwing, and automatically falls back to
/// CPU ARM64 NEON (<c>GpuLayerCount = 0</c>) when Vulkan is unavailable.
/// </summary>
public static class LlamaVulkanBackendConfigurator
{
    private static readonly Lock ConfigLock = new();
    private static bool _lastKnownVulkanActive;

    public static LlamaBackendProbeResult Configure(
        int requestedGpuLayers,
        string? customVulkanLibraryPath = null,
        Func<string, bool>? fileExists = null,
        Func<bool>? isLibraryAlreadyLoaded = null,
        Func<bool, string?, bool>? applyNativeConfig = null)
    {
        var checkExists = fileExists ?? File.Exists;
        var checkLoaded = isLibraryAlreadyLoaded ?? (() => NativeLibraryConfig.LLama.LibraryHasLoaded);
        var applyConfig = applyNativeConfig ?? ApplyDefaultNativeConfig;

        lock (ConfigLock)
        {
            if (requestedGpuLayers <= 0)
            {
                if (!checkLoaded())
                {
                    try
                    {
                        applyConfig(false, null);
                    }
                    catch
                    {
                        // Ignore backend configuration failure when explicitly requesting CPU fallback
                    }
                }

                _lastKnownVulkanActive = false;
                return new LlamaBackendProbeResult(
                    VulkanConfigured: false,
                    EffectiveGpuLayerCount: 0,
                    CustomLibraryPath: null,
                    Reason: "CPU ARM64 NEON mode requested (GpuLayerCount = 0).");
            }

            if (checkLoaded())
            {
                var effectiveLayers = _lastKnownVulkanActive ? requestedGpuLayers : 0;
                return new LlamaBackendProbeResult(
                    VulkanConfigured: _lastKnownVulkanActive,
                    EffectiveGpuLayerCount: effectiveLayers,
                    CustomLibraryPath: null,
                    Reason: _lastKnownVulkanActive
                        ? "LLama native library already loaded with Vulkan; reusing active backend."
                        : "LLama native library already loaded on CPU; skipping reconfiguration safely.");
            }

            var resolvedCustomPath = !string.IsNullOrWhiteSpace(customVulkanLibraryPath) && checkExists(customVulkanLibraryPath)
                ? customVulkanLibraryPath
                : null;

            try
            {
                var vulkanReady = applyConfig(true, resolvedCustomPath);
                if (vulkanReady)
                {
                    _lastKnownVulkanActive = true;
                    return new LlamaBackendProbeResult(
                        VulkanConfigured: true,
                        EffectiveGpuLayerCount: requestedGpuLayers,
                        CustomLibraryPath: resolvedCustomPath,
                        Reason: resolvedCustomPath is not null
                            ? $"Configured custom Vulkan backend at '{resolvedCustomPath}'."
                            : "Configured LLamaSharp Vulkan backend.");
                }
            }
            catch
            {
                // Fall through to safe CPU ARM64 NEON fallback
            }

            _lastKnownVulkanActive = false;
            return new LlamaBackendProbeResult(
                VulkanConfigured: false,
                EffectiveGpuLayerCount: 0,
                CustomLibraryPath: null,
                Reason: "Vulkan backend unavailable; automatically fell back to CPU ARM64 NEON (GpuLayerCount = 0).");
        }
    }

    private static bool ApplyDefaultNativeConfig(bool preferVulkan, string? customLibraryPath)
    {
        if (NativeLibraryConfig.LLama.LibraryHasLoaded)
        {
            return _lastKnownVulkanActive;
        }

        if (!preferVulkan)
        {
            NativeLibraryConfig.All
                .WithVulkan(false)
                .WithAutoFallback(true);
            return false;
        }

        if (!string.IsNullOrWhiteSpace(customLibraryPath))
        {
            NativeLibraryConfig.LLama
                .WithLibrary(customLibraryPath);
            return true;
        }

        NativeLibraryConfig.All
            .WithVulkan(true)
            .WithAutoFallback(true);

        if (NativeLibraryConfig.LLama.DryRun(out var selectedLibrary) &&
            selectedLibrary is NativeLibraryWithVulkan)
        {
            return true;
        }

        return false;
    }
}
