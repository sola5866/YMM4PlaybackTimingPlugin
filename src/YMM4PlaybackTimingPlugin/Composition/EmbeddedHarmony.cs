using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace YMM4PlaybackTimingPlugin.Composition
{
    // アセンブリの読み込みコンテキストが存続する間、依存 DLL の解決を担当する。
    internal static class EmbeddedHarmony
    {
#pragma warning disable CA2255 // プラグインの生成前に依存 DLL を解決できるよう、モジュール初期化子を使う。
        [ModuleInitializer]
        internal static void Initialize() => AssemblyLoadContext.GetLoadContext(typeof(EmbeddedHarmony).Assembly)!.Resolving += Resolve;
#pragma warning restore CA2255

        private static Assembly? Resolve(AssemblyLoadContext context, AssemblyName name)
        {
            if (name.Name != "0Harmony")
            {
                return null;
            }

            using var stream = typeof(EmbeddedHarmony).Assembly.GetManifestResourceStream("YMM4PlaybackTimingPlugin.Dependencies.0Harmony.dll");
            return stream is null ? null : context.LoadFromStream(stream);
        }
    }
}
