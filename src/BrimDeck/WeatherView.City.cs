using Lens = BrimDeck.Core.WeatherMetric;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;
using City = BrimDeck.Core.City;
using State = BrimDeck.WeatherData.State;
namespace BrimDeck;

internal sealed partial class WeatherView : UserControl
{
    internal sealed record CityChoice(string Label, bool Selected, int Index);

    private bool AutoSelected => state.Selected < 0 || state.Selected >= state.Cities.Count;
    private string AutoCityName => _autoCityName == "当前位置" ? "" : _autoCityName;
    internal string CityLabel => NameOf(full: true);
    internal string CityLabelShort => NameOf(full: false);
    private string NameOf(bool full)
    {
        string name = AutoSelected
            ? AutoCityName
            : state.Selected >= 0 && state.Selected < state.Cities.Count ? state.Cities[state.Selected].Name : "";
        string label = full ? City.BriefOf(name) : City.FirstOf(name);
        return label.Length > 0 ? label : Loc.T("自动定位", "Auto location");
    }
    internal string AutoMenuLabel => Loc.T("自动定位", "Auto location");
    internal List<CityChoice> CityChoices()
    {
        var choices = new List<CityChoice> { new(AutoMenuLabel, AutoSelected, -1) };
        for (int i = 0; i < state.Cities.Count; i++) choices.Add(new CityChoice(state.Cities[i].Brief, !AutoSelected && state.Selected == i, i));
        return choices;
    }
    internal async Task ChooseCityAsync(int index)
    {
        if (state.Selected == index) return;
        state.Selected = index; _app.QueueSave();
        foreach (var deck in _app.Decks) deck.WeatherSelectionChanged(this);
        await Refresh();
    }
    // 设置页增删/切换城市或切换天气样式后视图仍展开时走这里：先即时同步样式，再按最新选择刷新。
    internal void ReloadSettings()
    {
        if (!IsLoaded || !IsVisible) return;
        state = WeatherData.Load(() => _app.Settings);
        if (_last is { } snap && (_drawnStyle != _app.Settings.Weather.Style || _drawnDotAnimate != _app.Settings.Weather.DotSkyAnimate))
        {
            _renderSignature = 0;
            Fit(Width, Height, force: true);
            Render(snap);
        }
        _ = Refresh();
    }
    internal Action? SettingsRequested;
}
