using TrackDeck.Configuration;
using TrackDeck.Core;

namespace TrackDeck.Input;

public sealed class AdaptiveTouchInputProvider : ITouchInputProvider
{
    private readonly ITouchInputProvider _rawProvider;
    private readonly ITouchInputProvider _simulatedProvider;
    private readonly IAppLogger _logger;
    private AppConfig _config = new();
    private ITouchInputProvider? _activeProvider;

    public AdaptiveTouchInputProvider(
        ITouchInputProvider rawProvider,
        ITouchInputProvider simulatedProvider,
        IAppLogger logger)
    {
        _rawProvider = rawProvider;
        _simulatedProvider = simulatedProvider;
        _logger = logger;

        _rawProvider.FrameReceived += ForwardFrame;
        _simulatedProvider.FrameReceived += ForwardFrame;
    }

    public string ProviderName => _activeProvider?.ProviderName ?? "none";

    public event EventHandler<TouchFrame>? FrameReceived;

    public void ApplyConfig(AppConfig config)
    {
        _config = config;
        _rawProvider.ApplyConfig(config);
        _simulatedProvider.ApplyConfig(config);
        _logger.Event("input.adaptive", "config-applied", new
        {
            mode = config.Behavior.InputProviderMode.ToString(),
            raw = _rawProvider.ProviderName,
            simulated = _simulatedProvider.ProviderName
        });
    }

    public void Start()
    {
        if (_activeProvider is not null)
        {
            return;
        }

        var mode = _config.Behavior.InputProviderMode;
        if (mode == InputProviderMode.Simulated)
        {
            Activate(_simulatedProvider, "config-simulated");
            return;
        }

        try
        {
            Activate(_rawProvider, mode == InputProviderMode.Auto ? "config-auto" : "config-raw");
        }
        catch (Exception ex)
        {
            _logger.Event("input.adaptive", "raw-provider-failed", new
            {
                reasonCode = "RAW_PROVIDER_START_FAILED",
                error = ex.Message
            }, level: "WARN");

            if (mode == InputProviderMode.Raw || mode == InputProviderMode.Auto)
            {
                Activate(_simulatedProvider, "raw-fallback");
            }
            else
            {
                throw;
            }
        }
    }

    public void Stop()
    {
        if (_activeProvider is null)
        {
            return;
        }

        _activeProvider.Stop();
        _logger.Event("input.adaptive", "provider-stopped", new
        {
            provider = _activeProvider.ProviderName
        });
        _activeProvider = null;
    }

    public void Dispose()
    {
        Stop();
        _rawProvider.Dispose();
        _simulatedProvider.Dispose();
    }

    public IReadOnlyList<TouchInputDeviceInfo> GetDevices()
    {
        var devices = _rawProvider.GetDevices();
        if (devices.Count > 0)
        {
            return devices;
        }

        return _simulatedProvider.GetDevices();
    }

    private void Activate(ITouchInputProvider provider, string reason)
    {
        provider.Start();
        _activeProvider = provider;
        _logger.Event("input.adaptive", "provider-started", new
        {
            provider = provider.ProviderName,
            reason
        });
    }

    private void ForwardFrame(object? sender, TouchFrame frame)
    {
        if (_activeProvider is null || sender is not ITouchInputProvider provider || !ReferenceEquals(provider, _activeProvider))
        {
            return;
        }

        FrameReceived?.Invoke(this, frame);
    }
}
