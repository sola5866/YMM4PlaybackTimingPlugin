using System.Globalization;
using YMM4PlaybackTimingPlugin.Composition;
using YMM4PlaybackTimingPlugin.Localization;
using YukkuriMovieMaker.Plugin;

namespace YMM4PlaybackTimingPlugin
{
    public sealed class YMM4PlaybackTimingPlugin : IPlugin, ILocalizePlugin, IAsyncDisposable
    {
        private static readonly PlaybackTimingStartup startup = new();

        public YMM4PlaybackTimingPlugin() => startup.Initialize();

        public string Name => PlaybackTimingResources.PluginName;

        public void SetCulture(CultureInfo cultureInfo)
        {
            PlaybackTimingResources.Culture = cultureInfo ?? throw new ArgumentNullException(nameof(cultureInfo));
        }

        public ValueTask DisposeAsync() => new(startup.CloseAsync());

        internal static bool IsTimingActive => startup.IsActive;
    }
}
