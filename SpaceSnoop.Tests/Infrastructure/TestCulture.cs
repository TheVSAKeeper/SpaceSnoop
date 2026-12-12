using KeepShell.Localization;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace SpaceSnoop.Tests;

internal static class TestCulture
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        var culture = CultureInfo.GetCultureInfo(Environment.GetEnvironmentVariable("SPACESNOOP_TEST_CULTURE") ?? "ru-RU");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.CurrentCulture = culture;
        var uiCulture = CultureInfo.GetCultureInfo(Environment.GetEnvironmentVariable("SPACESNOOP_TEST_UI_CULTURE") ?? "ru-RU");
        UiLanguage.Initialize(uiCulture);
    }
}
