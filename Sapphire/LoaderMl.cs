extern alias ML;
using System.IO;
using System.Runtime.CompilerServices;
using ML::MelonLoader;
using ML::MelonLoader.Utils;
using PrismLib.Bootstrap;

// release.sh stamps the version. HarmonyDontPatchAll: Sapphire patches itself, and MelonLoader would patch it all again.
[assembly: MelonInfo(typeof(Sapphire.LoaderMl), "Sapphire", "1.0.0-a12", "PrismMods", "https://github.com/PrismMods/Sapphire")]
[assembly: MelonGame("7th Beat Games", "A Dance of Fire and Ice")]
[assembly: HarmonyDontPatchAll]

namespace Sapphire
{
    /* Entry point of the MelonLoader build: Mods/Sapphire.dll, shipped files in Mods/SapphireFiles/,
       the player's in UserData/Sapphire/ (see PrismModHost). MelonLoader has no switch and no reload.
       No field or signature here may use a PrismLib.UI or Facet type: the class loads before
       ResolvePayload can find them. */
    public sealed class LoaderMl : MelonMod
    {
        private PrismModHost _host;

        // Early: UMMBridge lists the UMM mods before OnInitializeMelon, so a copy retired there would still run.
        public override void OnEarlyInitializeMelon()
        {
            var host = _host = PrismModHost.Melon("Sapphire", Info.Version, Path.GetDirectoryName(MelonEnvironment.ModsDirectory));
            host.Log = LoggerInstance.Msg;
            host.Warning = LoggerInstance.Warning;
            host.ResolvePayload();
            PrismBootstrap.SyncUi();   // before anything names a PrismLib.UI type, as in Startup.cs
            host.ImportUserFiles();
            host.RetireUmmCopy();
        }

        public override void OnInitializeMelon() => Run(_host);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Run(PrismModHost host)
        {
            MainClass.Setup(host);
            MainClass.SetEnabled(true);
        }

        public override void OnDeinitializeMelon() => MainClass.Unload();
    }
}
