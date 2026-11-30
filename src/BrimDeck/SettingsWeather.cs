using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
namespace BrimDeck;
public sealed partial class SettingsWindow
{
    internal const int WeatherSettingsPage = 24;
    private void WeatherSettings()
    {
        var state=WeatherData.Load(() => S);var cityRows=new StackPanel();bool active=true;
        // 每个城市一条独立请求：添加或刷新城市 B 不再取消还在加载的城市 A；定位单独一条。
        var fetchCts = new Dictionary<City, CancellationTokenSource>();
        CancellationTokenSource? locFetch = null;
        string autoName="当前位置";if(state.AutoKey.Length>0&&state.TrySnapshot(state.AutoKey,out var autoSnap))autoName=autoSnap.Name;
        var lifetime = new CancellationTokenSource();
        var collapsedPreview = new Border { Height = 96, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 12) };
        collapsedPreview.SetResourceReference(Border.BackgroundProperty, "SettingsInset");
        collapsedPreview.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        int locationVersion = 0;
        // 城市配额徽章：挂在「当前城市」标题右侧的细描边胶囊里，还有空位用绿色、加满转红色。
        var cityQuotaText=TextLine("",11,TextPrimary);cityQuotaText.VerticalAlignment=VerticalAlignment.Center;
        var cityQuota=new Border {Child=cityQuotaText,CornerRadius=new CornerRadius(10),Padding=new Thickness(9,2,9,2),Background=Brushes.Transparent,BorderBrush=(Brush)FindResource("SettingsBorder"),BorderThickness=new Thickness(1),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
        void UpdateCityQuota(){cityQuotaText.Text=$"{state.Cities.Count}/{DeckSettings.MaxWeatherCities}";cityQuotaText.Foreground=UI.Brush(state.Cities.Count<DeckSettings.MaxWeatherCities?_palette.Positive:_palette.Negative);}
        void Save() {try {_app.QueueSave(); }catch {}}
        void NotifyWeatherSelection(){foreach(var deck in _app.Decks) deck.WeatherSelectionChanged();}
        // 所有城市的当前有效来源：显式配置的固定不变，走默认的随凭据切换，逐项都要纳入比较。
        string SourceSignature() => string.Join("|", new[] { state.Schedule.SourceFor(null) }
            .Concat(state.Cities.Select(c => state.Schedule.SourceFor(c))));
        // Host / Key 改动若改变了任一城市的来源，就重绘选择器、预览与面板，别让界面停在上一个来源。
        void CredentialsChanged(string before)
        {
            Save();
            HeFengMonitor.Invalidate();
            if (SourceSignature() != before) { Fill(); FillCollapsedPreview(); NotifyWeatherSelection(); }
        }
        // 城市清单用同一套列宽，间隔也是真实的列：拖拽位 / 间隔 / 城市 / 间隔 / 天气 / 间隔 / 温度 / 间隔 / 数据源 / 间隔 / 删除。
        // 列头、数据行、搜索页脚共用它，文字和控件落在同一列而不是靠相邻列硬挤。
        Grid CityGrid()
        {
            var grid=new Grid();
            foreach(double width in new[]{24.0,12.0,0.0,16.0,(Loc.IsEnglish ? 98.0 : 74.0),6.0,(Loc.IsEnglish ? 72.0 : 40.0),14.0,112.0,8.0,66.0,4.0,28.0})
                grid.ColumnDefinitions.Add(new ColumnDefinition {Width=width==0 ? new GridLength(1,GridUnitType.Star) : new GridLength(width)});
            return grid;
        }
        // 城市行标题取第一级（区县或城市），副标题是接口返回的完整层级，名称原样展示。
        static string TitleName(string full)
        {
            var levels=City.SplitLevels(full);
            return levels.Length==0 ? full : levels[0];
        }
        void Fill()
        {
            UpdateCityQuota();
            cityRows.Children.Clear();
            var movable=new StackPanel();
            const double cityRowHeight=54;
            for(int i=-1;i<state.Cities.Count;i++) {
                bool selected=i==state.Selected;var city=i<0?null:state.Cities[i];
                string? temperature=null;int code=-1;bool day=true;
                string name=Loc.T("自动定位","Auto location");string? subtitle=null;
                if(city is null){
                    string local=autoName;
                    if(state.TrySnapshot(state.DisplayAutoKey,out var snap)){
                        temperature=snap.Temperature is { } t && double.IsFinite(t)?$"{t:0}°":"--";code=snap.WeatherCode??-1;day=snap.IsDay;
                        if(!snap.Name.Contains("当前位置"))local=snap.Name;
                    }
                    if(local.Trim().Length>0&&!local.Contains("当前位置"))subtitle=local;
                } else {
                    name=TitleName(city.Name);subtitle=city.Name;
                    if(state.TrySnapshot(state.KeyFor(city),out var snap)){temperature=snap.Temperature is { } t && double.IsFinite(t)?$"{t:0}°":"--";code=snap.WeatherCode??-1;day=snap.IsDay;}
                }
                var grid=CityGrid();var sources=WeatherSources.All;
                if(selected){
                    var bar=new Border {Width=3,CornerRadius=new CornerRadius(0,2,2,0),Background=(Brush)FindResource("SettingsAccent"),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Stretch,IsHitTestVisible=false};
                    Grid.SetColumn(bar,0);grid.Children.Add(bar);
                }
                if(city is not null){
                    var grip=new GripHandle {Width=22,Background=Brushes.Transparent,Cursor=Cursors.SizeAll,Child=Grip(TextTertiary),VerticalAlignment=VerticalAlignment.Center};
                    Grid.SetColumn(grip,0);grid.Children.Add(grip);
                }
                var labels=new StackPanel {VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)};
                var title=TextLine(name,13,TextPrimary,FontWeights.SemiBold);title.TextTrimming=TextTrimming.CharacterEllipsis;labels.Children.Add(title);
                if(subtitle is not null){var detail=TextLine(subtitle,11,TextSecondary);detail.TextTrimming=TextTrimming.CharacterEllipsis;labels.Children.Add(detail);}
                Grid.SetColumn(labels,2);grid.Children.Add(labels);
                var conditions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (code >= 0)
                {
                    conditions.Children.Add(new WeatherGlyph(code, day) { Width = 24, Height = 24, IsHitTestVisible = false });
                    string description = code == 0 && !day ? Loc.T("晴", "Clear") : WeatherVisuals.Condition(code);
                    var label = TextLine(description, 12, TextPrimary);
                    label.MaxWidth = Loc.IsEnglish ? 70 : 46;
                    label.TextWrapping = TextWrapping.NoWrap;
                    label.TextTrimming = TextTrimming.CharacterEllipsis;
                    label.VerticalAlignment = VerticalAlignment.Center;
                    label.Margin = new Thickness(4, 0, 0, 0);
                    label.ToolTip = description;
                    conditions.Children.Add(label);
                }
                var temperatureLabel = TextLine(temperature ?? "--", 14, TextPrimary, FontWeights.SemiBold);
                temperatureLabel.HorizontalAlignment = HorizontalAlignment.Center;
                temperatureLabel.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(temperatureLabel, 6);
                grid.Children.Add(temperatureLabel);
                Grid.SetColumn(conditions, 4); grid.Children.Add(conditions);
                var picker=new ComboBox {Width=108,Height=28,FontSize=11,Margin=new Thickness(0),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Style=(Style)FindResource("SettingsCombo"),
                    ItemsSource=sources.Select(source=>source.Info.Name).ToArray(),SelectedIndex=Array.FindIndex(sources,source=>source.Info.Id==state.Schedule.SourceFor(city))};
                PopupMotion.Attach(picker);
                picker.SelectionChanged+=(_,_)=>{
                    if(picker.SelectedIndex<0)return;
                    state.Schedule.CitySources[city?.StorageKey() ?? "auto"]=sources[picker.SelectedIndex].Info.Id;
                    Save();Fill();FillCollapsedPreview();
                    if (state.Selected < 0 ? city is null : city is not null && state.Cities.IndexOf(city)==state.Selected) NotifyWeatherSelection();
                    _=RefreshCityWeatherAsync(city);
                };
                Grid.SetColumn(picker,8);grid.Children.Add(picker);
                bool supportsWarnings = WeatherSources.Find(state.Schedule.SourceFor(city))?.Info.Domains.Contains(WeatherDomain.Warning) == true;
                var warningToggle = NoticeToggle(name + " · " + Loc.T("预警通知", "Alert notifications"),
                    supportsWarnings && state.Schedule.WarningsEnabled(city), enabled =>
                    {
                        var key = city?.StorageKey() ?? "auto";
                        if (enabled) state.Schedule.MutedWarningCities.Remove(key);
                        else state.Schedule.MutedWarningCities.Add(key);
                        Save();
                    }, supportsWarnings);
                warningToggle.Padding = new Thickness(0);
                warningToggle.HorizontalAlignment = HorizontalAlignment.Center;
                if (!supportsWarnings) {
                    warningToggle.ToolTip = Loc.T("当前数据源不提供天气预警", "This source does not provide weather alerts");
                    ToolTipService.SetShowOnDisabled(warningToggle, true);
                }
                Grid.SetColumn(warningToggle,10);grid.Children.Add(warningToggle);
                if(city is not null){
                    var remove=new Button {Style=(Style)FindResource("SettingsGlyphButton"),ToolTip=Loc.T("删除城市","Remove city"),Width=22,Height=24,Padding=new Thickness(0),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,10,0)};
                    var cross=Stroke("M 0,0 L 8,8 M 8,0 L 0,8",8,8,TextSecondary);
                    cross.SetBinding(Shape.StrokeProperty,new System.Windows.Data.Binding("Foreground"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,typeof(Button),1)});
                    remove.Content=cross;
                    remove.Click+=(_,_)=>{int at=state.Cities.IndexOf(city);if(at<0)return;state.Cities.RemoveAt(at);if(fetchCts.TryGetValue(city,out var dropped)){dropped.Cancel();dropped.Dispose();fetchCts.Remove(city);}if(state.Selected==at)state.Selected=-1;else if(state.Selected>at)state.Selected--;Save();NotifyWeatherSelection();Fill();FillCollapsedPreview();UpdateAdd();};
                    Grid.SetColumn(remove,12);grid.Children.Add(remove);
                }
                void Select(){state.Selected=city is null ? -1 : state.Cities.IndexOf(city);Save();NotifyWeatherSelection();Fill();FillCollapsedPreview();}
                var frame=new Border {Child=grid,Height=cityRowHeight,Tag=city,RenderTransform=new TranslateTransform(),
                    Background=selected?(Brush)FindResource("SettingsAccentTint"):Brushes.Transparent,
                    BorderBrush=UI.Brush(_palette.RowDivider),BorderThickness=new Thickness(0,city is null?0:1,0,0),Cursor=System.Windows.Input.Cursors.Hand};
                frame.Focusable = true;
                System.Windows.Automation.AutomationProperties.SetName(frame, name);
                frame.KeyDown += (_, e) => { if (frame.IsKeyboardFocused && e.Key is Key.Enter or Key.Space) { Select(); e.Handled = true; } };
                frame.MouseLeftButtonUp+=(_,e)=>{
                    bool overGrip=grid.Children.OfType<GripHandle>().Any(handle=>handle.IsMouseOver);
                    if(!picker.IsMouseOver && !warningToggle.IsMouseOver && !overGrip && e.OriginalSource is not Button)Select();
                };
                if(city is null) { cityRows.Children.Add(frame); continue; }
                movable.Children.Add(frame);
                var gripHandle=grid.Children.OfType<GripHandle>().First();
                AttachDrag(gripHandle,name,()=>movable,cityRowHeight,list=>
                {
                    var current=state.Selected>=0 ? state.Cities[state.Selected] : null;
                    state.Cities=list.Children.OfType<Border>().Select(row=>(City)row.Tag).ToList();
                    state.Selected=current is null ? -1 : state.Cities.IndexOf(current);
                    foreach(var row in list.Children.OfType<Border>())row.BorderThickness=new Thickness(0,1,0,0);
                    Save();
                });
            }
            cityRows.Children.Add(movable);
        }
        SectionTitle(Loc.T("当前城市","Current city"),cityQuota);
        // 设置页打开即尝试定位：成功则刷新「自动定位」行展示当地城市名，不干扰其余行。
        async Task DetectAsync()
        {
            try
            {
                int version = ++locationVersion;
                var source = state.Schedule.SourceFor(null);
                var local = await WeatherData.LocateAsync(state.Schedule, lifetime.Token);
                if (!active || version != locationVersion || local is null || source != state.Schedule.SourceFor(null)) return;
                state.LocatedCity = local;
                WeatherLive.Located(local);
                autoName = local.Name;
                Fill();
                FillCollapsedPreview();
            }
            catch { }
        }
        var input=new TextBox {Width=250,Height=31,Style=(Style)FindResource("SettingsField")};
        var placeholder=new TextBlock {Text=Loc.T("支持中英文","Chinese or English"),FontSize=13,Foreground=(Brush)FindResource("SettingsTextSecondary"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,0,0),IsHitTestVisible=false};void UpdatePlaceholder()=>placeholder.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;input.TextChanged+=(_,_)=>UpdatePlaceholder();
        var inputHost=new Grid {Width=250};inputHost.Children.Add(input);inputHost.Children.Add(placeholder);UpdatePlaceholder();
        // 搜索反馈：输入框右侧转圈 + 下拉里明确写「搜索中/未找到」，避免用户以为界面没反应。
        var spinTransform=new RotateTransform();
        var spinner=new System.Windows.Shapes.Path {
            Data=Geometry.Parse("M 8,1.6 A 6.4,6.4 0 1 1 1.6,8"),
            Stroke=(Brush)FindResource("SettingsAccent"),StrokeThickness=2,StrokeStartLineCap=PenLineCap.Round,
            Width=16,Height=16,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,
            Margin=new Thickness(0,0,10,0),IsHitTestVisible=false,Visibility=Visibility.Collapsed,
            RenderTransformOrigin=new Point(.5,.5),RenderTransform=spinTransform
        };
        var spinAnimation=new System.Windows.Media.Animation.DoubleAnimation(0,360,TimeSpan.FromMilliseconds(750)) {RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever};
        inputHost.Children.Add(spinner);
        var loading=TextLine(Loc.T("搜索中…","Searching…"),11,TextSecondary);loading.Margin=new Thickness(8,7,8,7);
        // 「空结果」与「请求失败」分开提示：超时/限流不是「没有这个城市」，文案必须说清楚。
        string noResultText=Loc.T("未找到匹配城市","No matching city");
        string failedText=Loc.T("搜索失败，请稍后重试","Search failed, try again later");
        var empty=TextLine(noResultText,11,TextSecondary);empty.Margin=new Thickness(8,7,8,7);empty.Visibility=Visibility.Collapsed;
        // 绑定城市模型唯一的全称字段：用 nameof 让字段改名在编译期暴露，避免搜索结果再次显示为空。
        var options=new ListBox {MaxHeight=240,DisplayMemberPath=nameof(City.Name),Style=(Style)FindResource("SettingsSearchList")};
        var popupBody=new StackPanel();popupBody.Children.Add(loading);popupBody.Children.Add(options);popupBody.Children.Add(empty);
        var popup=new Popup {PlacementTarget=input,Placement=PlacementMode.Bottom,StaysOpen=false,AllowsTransparency=true,Child=new Border {Width=250,Background=(Brush)FindResource("SettingsInput"),BorderBrush=(Brush)FindResource("SettingsBorder"),BorderThickness=new Thickness(1),Padding=new Thickness(4),Margin=new Thickness(0,4,0,0),CornerRadius=new CornerRadius(6),Child=popupBody}};
        PopupMotion.Attach(popup);
        void ShowSearching(bool on)
        {
            spinner.Visibility=on?Visibility.Visible:Visibility.Collapsed;
            if(on && Soft.Enabled) spinTransform.BeginAnimation(RotateTransform.AngleProperty,spinAnimation);
            else {spinTransform.BeginAnimation(RotateTransform.AngleProperty,null);spinTransform.Angle=0;}
            loading.Visibility=on?Visibility.Visible:Visibility.Collapsed;
            if(on) empty.Visibility=Visibility.Collapsed;
        }
        // 状态按钮与配额计数器提前声明：按钮回调和添加城市触发的刷新都会引用到它们，晚声明会被判定为未赋值。
        var requestsToday = TextLine("",12,TextSecondary);
        var dailyCounter=TextLine("",11,TextSecondary);dailyCounter.VerticalAlignment=VerticalAlignment.Center;
        var monthlyCounter=TextLine("",11,TextSecondary);monthlyCounter.VerticalAlignment=VerticalAlignment.Center;
        var statusDot = new Ellipse {Width = 7, Height = 7, Fill = UI.Brush(TextTertiary)};
        var statusText = TextLine(Loc.T("未测试", "Not tested"), 11, TextSecondary);
        statusText.VerticalAlignment = VerticalAlignment.Center; statusText.Margin = new Thickness(6, 0, 0, 0);
        var statusContent = new StackPanel {Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center};
        statusContent.Children.Add(statusDot); statusContent.Children.Add(statusText);
        // 一个按钮同时承担两件事：圆点与文字是连通性状态，点击它就发一次真实请求手动测试。
        var statusButton = new Button {Style = (Style)FindResource("SettingsOutlineButton"), Content = statusContent,
            Height = 28, MinWidth = 108, Padding = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center};
        bool testing = false;
        statusButton.Click += async (_, _) =>
        {
            if (testing) return;
            testing = true; statusButton.IsEnabled = false;
            statusText.Text = Loc.T("测试中…", "Testing…");
            statusText.Foreground = UI.Brush(TextSecondary); statusDot.Fill = UI.Brush(TextSecondary);
            int version = HeFengMonitor.Generation;
            HeFengCheck? result = null;
            try { result = await HeFengSource.ProbeAsync(state.Schedule, lifetime.Token); }
            catch (OperationCanceledException) when (!active) { }
            catch { result = new(HeFengState.Failed, Loc.T("无法完成测试", "Test could not complete"), default); }
            finally
            {
                testing = false;
                if (active)
                {
                    statusButton.IsEnabled = true;
                    UpdateCounters();
                    RenderStatus(version == HeFengMonitor.Generation && result is not null ? result : HeFengMonitor.Current);
                }
            }
        };
        // 状态由 HeFengMonitor 按真实 HTTP 结果回报，设置页只负责把状态画到按钮上。
        void RenderStatus(HeFengCheck check)
        {
            if (testing) return;
            var (text, brush) = check.State switch
            {
                HeFengState.Connected => (Loc.T("已连通", "Connected"), UI.Brush(_palette.Positive)),
                HeFengState.NotSent => (Loc.T("未发出", "Not sent"), UI.Brush(TextSecondary)),
                HeFengState.Failed => (Loc.T("连接失败", "Failed"), UI.Brush(_palette.Negative)),
                _ => (Loc.T("未测试", "Not tested"), UI.Brush(TextTertiary))
            };
            statusText.Text = text; statusText.Foreground = brush; statusDot.Fill = brush;
            statusButton.ToolTip = check.State == HeFengState.Untested
                ? Loc.T("点击测试连通性（计入配额）；刷新天气时也会自动检测", "Click to test connectivity (counts toward quota); a weather refresh also checks it")
                : $"{check.Detail} · {check.Elapsed.TotalSeconds:0.0}s · " + Loc.T("点击重新测试", "Click to test again");
        }
        void OnStatusChanged(HeFengCheck check)
        {
            // HTTP 回调在线程池上，WPF 控件只能在 UI 线程更新。
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => RenderStatus(HeFengMonitor.Current))); return; }
            RenderStatus(HeFengMonitor.Current);
        }

        RenderStatus(HeFengMonitor.Current);
        City? picked=null;bool programmatic=false;CancellationTokenSource? pending=null;
        // 城市上限与 DeckSettings.Normalize 共用同一常量：满了就禁用添加并说明原因，不会出现「加了却被规范化丢掉」。
        bool CanAdd() => state.Cities.Count < DeckSettings.MaxWeatherCities;
        string AtCapTip() => Loc.T($"最多添加 {DeckSettings.MaxWeatherCities} 个城市，请先删除一个", $"At most {DeckSettings.MaxWeatherCities} cities; remove one first");
        Button add=null!; add=ActionButton(Loc.T("添加","Add"),()=> {if(picked is null||state.Cities.Contains(picked)||!CanAdd())return;var city=picked;state.Cities.Add(city);Save();Fill();FillCollapsedPreview();UpdateAdd();input.Clear();_=RefreshCityWeatherAsync(city);});add.Style=(Style)FindResource("SettingsPrimaryButton");add.IsEnabled=false;add.Margin=new Thickness(10,0,0,0);
        void UpdateAdd(){add.IsEnabled=picked is not null&&!state.Cities.Contains(picked)&&CanAdd();System.Windows.Controls.ToolTipService.SetToolTip(add,CanAdd()?null:AtCapTip());}
        Fill();
        _ = DetectAsync();
        void PickCity(City city){picked=city;popup.IsOpen=false;programmatic=true;input.Text=city.Name;programmatic=false;UpdateAdd();}
        options.SelectionChanged+=(_,_)=>{if(options.SelectedItem is City city)PickCity(city);};
        // Popup StaysOpen=false 时点列表项会先让输入框失焦、弹窗提前关闭，SelectionChanged 可能来不及触发；
        // 在隧道阶段的 PreviewMouseLeftButtonDown 直接取命中项 DataContext 选中，保证一点就中。
        options.PreviewMouseLeftButtonDown+=(_,e)=>{var fe=e.OriginalSource as FrameworkElement;if(fe?.DataContext is City city){PickCity(city);e.Handled=true;}};
        input.TextChanged+=async (_,_)=>{
            if(programmatic)return;
            pending?.Cancel();pending?.Dispose();pending=new();var token=pending.Token;picked=null;add.IsEnabled=false;
            options.ItemsSource=null;options.SelectedIndex=-1;options.Visibility=Visibility.Visible;empty.Text=noResultText;empty.Visibility=Visibility.Collapsed;
            var query=input.Text.Trim();
            if(query.Length<2){ShowSearching(false);popup.IsOpen=false;return;}
            ShowSearching(true);popup.IsOpen=true;
            try {
                await Task.Delay(350,token);
                var found=await WeatherData.Search(query,state.Schedule,token);
                if(pending is null||token!=pending.Token||!active)return;
                options.ItemsSource=found;
                bool any=found.Count>0;
                options.Visibility=any?Visibility.Visible:Visibility.Collapsed;
                empty.Text=noResultText;
                empty.Visibility=any?Visibility.Collapsed:Visibility.Visible;

            }
            catch(OperationCanceledException){ }
            catch { if(pending is not null&&token==pending.Token){options.ItemsSource=null;options.Visibility=Visibility.Collapsed;empty.Text=failedText;empty.Visibility=Visibility.Visible;} }
            finally { if(active){UpdateCounters(); if(pending is not null&&token==pending.Token)ShowSearching(false);} }
        };
        // 搜索行与城市行共用列宽，作为清单页脚；添加按钮落在数据源列，整组收进一张卡。
        var foot=CityGrid();
        var glass=new Grid {Width=15,Height=15,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
        glass.Children.Add(new Ellipse {Width=10,Height=10,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,Fill=Brushes.Transparent,Stroke=UI.Brush(TextSecondary),StrokeThickness=1.2});
        glass.Children.Add(new Line {X1=7.5,Y1=7.5,X2=12.5,Y2=12.5,Stroke=UI.Brush(TextSecondary),StrokeThickness=1.2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round});
        Grid.SetColumn(glass,0);foot.Children.Add(glass);
        Grid.SetColumn(inputHost,2);Grid.SetColumnSpan(inputHost,6);foot.Children.Add(inputHost);
        Grid.SetColumn(add,8);add.Width=108;add.Height=28;add.Margin=new Thickness(0);add.HorizontalAlignment=HorizontalAlignment.Center;foot.Children.Add(add);
        var footBorder=new Border {Child=foot,Height=48,BorderBrush=UI.Brush(_palette.RowDivider),BorderThickness=new Thickness(0,1,0,0)};
        var cityHeader=CityGrid();
        void Head(string text,int column,TextAlignment alignment=TextAlignment.Left,double right=0,double left=0)
        {
            var label=TextLine(text,11,TextTertiary);label.VerticalAlignment=VerticalAlignment.Center;label.TextAlignment=alignment;
            if(right>0||left>0)label.Margin=new Thickness(left,0,right,0);
            Grid.SetColumn(label,column);cityHeader.Children.Add(label);
        }
        Head(Loc.T("城市","City"),2);Head(Loc.T("天气","Weather"),4,TextAlignment.Center);Head(Loc.T("温度","Temperature"),6,TextAlignment.Center);Head(Loc.T("数据源","Source"),8,TextAlignment.Center);Head(Loc.T("预警通知","Alerts"),10,TextAlignment.Center);
        var headBorder=new Border {Child=cityHeader,Height=30,BorderBrush=UI.Brush(_palette.RowDivider),BorderThickness=new Thickness(0,0,0,1)};
        var cityList=new StackPanel();cityList.Children.Add(headBorder);cityList.Children.Add(cityRows);cityList.Children.Add(footBorder);
        var cityCard=new Border {Child=cityList,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),Margin=new Thickness(0,0,0,28)};
        cityCard.SetResourceReference(Border.BackgroundProperty,"SettingsSurface");
        cityCard.SetResourceReference(Border.BorderBrushProperty,"SettingsBorder");
        Target.Children.Add(cityCard);
        var hefengCard = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(16, 14, 16, 16), Margin = new Thickness(0, 0, 0, 28) };
        hefengCard.SetResourceReference(Border.BackgroundProperty, "SettingsSurface");
        hefengCard.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        var cardBody = new StackPanel();
        var cardHeading = TextLine(Loc.T("和风天气", "QWeather"), 14, TextPrimary, FontWeights.SemiBold);
        cardHeading.VerticalAlignment = VerticalAlignment.Center;
        // 标题右侧的按钮既显示连通性状态，也负责发起手动测试。
        var cardHeadingRow = new DockPanel {Margin = new Thickness(0, 0, 0, 14)};
        DockPanel.SetDock(statusButton, Dock.Right); cardHeadingRow.Children.Add(statusButton); cardHeadingRow.Children.Add(cardHeading);
        cardBody.Children.Add(cardHeadingRow);
        var cardGrid = new Grid();
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition());
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition());
        cardGrid.RowDefinitions.Add(new RowDefinition());
        cardGrid.RowDefinitions.Add(new RowDefinition());
        FrameworkElement CardField(string label, FrameworkElement input, FrameworkElement? counter, int row, int column)
        {
            var cell = new StackPanel();
            if (row > 0) cell.Margin = new Thickness(0, 14, 0, 0);
            var caption = TextLine(label, 12, TextSecondary);
            caption.VerticalAlignment = VerticalAlignment.Center;
            var captionLine = new DockPanel();
            if (counter is not null)
            {
                DockPanel.SetDock(counter, Dock.Right); counter.VerticalAlignment = VerticalAlignment.Center;
                captionLine.Children.Add(counter);
            }
            captionLine.Children.Add(caption);
            captionLine.Margin = new Thickness(0, 0, 0, 6);
            cell.Children.Add(captionLine);
            input.HorizontalAlignment = HorizontalAlignment.Stretch;
            cell.Children.Add(input);
            Grid.SetRow(cell, row); Grid.SetColumn(cell, column);
            return cell;
        }
        TextBox TextField(string value, Action<string> save)
        {
            var box = new TextBox { Style = (Style)FindResource("SettingsField"), Text = value };
            box.TextChanged += (_, _) => save(box.Text);
            return box;
        }
        PasswordBox SecretField()
        {
            var box = new PasswordBox { Style = (Style)FindResource("SettingsPassword"), MaxLength = 4096 };
            string saved;
            try { saved = WeatherSecrets.Key; }
            catch
            {
                box.IsEnabled = false;
                var message = Loc.T("无法读取已保存的密钥。请检查密钥文件后重新打开设置。", "Cannot read the saved key. Check the secret store and reopen settings.");
                cardBody.Children.Add(TextLine(message, 11, TextSecondary));
                return box;
            }
            box.Password = saved;
            bool restoring = false;
            box.PasswordChanged += (_, _) =>
            {
                if (restoring) return;
                string value = box.Password;
                try { WeatherSecrets.Write(value); }
                catch
                {
                    restoring = true;
                    try { box.Password = saved; } finally { restoring = false; }
                    MessageBox.Show(this, Loc.T("密钥保存失败。请检查写入权限后重试。", "Could not save the key. Check write permissions and retry."));
                    return;
                }
                saved = value;
                // 不再单独记一个「已配置」布尔值：WeatherSettings.HeFengKeyConfigured 直接读密钥存储，
                // 否则两处各存一份，迟早不同步（表现为手动测试能连通、正式取数却没有来源）。
                string before = SourceSignature();
                CredentialsChanged(before);
            };
            return box;
        }
        // 已用/上限计数：挂在字段标签右侧；上限为 0 时分母显示 ∞。改动上限后立即刷新。
        void UpdateCounters()
        {
            var used=WeatherSources.All.Select(source=>(Name:source.Info.Id=="hefeng"?Loc.T("和风","QWeather"):source.Info.Name,Count:RequestGate.Today(source.Info.Id)))
                .Append((Name:ChinaDailySupplement.Name,Count:RequestGate.Today(ChinaDailySupplement.Id))).Append((Name:Loc.T("和风地名","QWeather search"),Count:RequestGate.Today(HeFengSource.GeoId))).Where(item=>item.Count>0).ToArray();
            requestsToday.Text = used.Length==0?Loc.T("尚未发起请求","No requests yet"):string.Join(" · ",used.Select(item=>$"{item.Name} {item.Count}"));
            string Ratio(int used,int limit)=>$"{used}/{(limit==0?"∞":limit.ToString())}";
            dailyCounter.Text=Ratio(RequestGate.Today("hefeng"),state.Schedule.HeFengDailyLimit);
            monthlyCounter.Text=Ratio(RequestGate.ThisMonth("hefeng"),state.Schedule.HeFengMonthlyLimit);
        }
        UpdateCounters();
        TextBox LimitField(Func<int> read, Action<int> write, Action? changed = null)
        {
            // 0 在界面上显示成「无限」，写回去的仍然是 int 0；聚焦时清空占位文字，直接输入数字即可。
            string unlimited = Loc.T("无限", "Unlimited");
            var input = new TextBox { Style = (Style)FindResource("SettingsField") };
            void Show() => input.Text = read() == 0 ? unlimited : read().ToString();
            Show();
            void Commit()
            {
                string text = input.Text.Trim();
                int value;
                if (text.Length == 0 || text == unlimited) value = 0;
                else if (!int.TryParse(text, out value) || value < 0) value = read();
                if (value != read()) { write(value); Save(); changed?.Invoke(); }
                Show();
            }
            input.GotKeyboardFocus += (_, _) => { if (read() == 0) input.Clear(); };
            input.LostKeyboardFocus += (_, _) => Commit();
            input.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { Commit(); e.Handled = true; } };
            return input;
        }
        cardGrid.Children.Add(CardField(Loc.T("API Host", "API Host"),
            TextField(state.Schedule.HeFengHost, text => { string before = SourceSignature(); state.Schedule.HeFengHost = text; CredentialsChanged(before); }), null, 0, 0));
        cardGrid.Children.Add(CardField(Loc.T("API Key", "API Key"),
            SecretField(), null, 0, 2));
        cardGrid.Children.Add(CardField(Loc.T("每日上限", "Daily limit"),
            LimitField(() => state.Schedule.HeFengDailyLimit, v => state.Schedule.HeFengDailyLimit = v, UpdateCounters), dailyCounter, 1, 0));
        cardGrid.Children.Add(CardField(Loc.T("每月上限", "Monthly limit"),
            LimitField(() => state.Schedule.HeFengMonthlyLimit, v => state.Schedule.HeFengMonthlyLimit = v, UpdateCounters), monthlyCounter, 1, 2));
        cardBody.Children.Add(cardGrid);
        hefengCard.Child = cardBody;
        Target.Children.Add(hefengCard);
        // 收起时的预览：和真实收起态用同一份组装，改一个开关就重画，看到的就是面板上的样子。
        void PreviewNote(string text)
        {
            var words = TextLine(text, 12, TextSecondary);
            words.HorizontalAlignment = HorizontalAlignment.Center; words.VerticalAlignment = VerticalAlignment.Center;
            collapsedPreview.Child = words;
        }
        void FillCollapsedPreview()
        {
            // 选中城市时按城市核对缓存；自动定位时传 null，让预览沿用收起面板已验证的定位身份，
            // 本次设置页定位失败也不会让一份有效的缓存读数显示成「暂无天气数据」。
            var city = state.Selected >= 0 && state.Selected < state.Cities.Count ? state.Cities[state.Selected] : null;
            var reading = WeatherLive.Preview(city, S.Weather.SourceFor(city));
            string name; double? temperature, feels; int? code; bool day;
            if (reading is { } live)
                (name, temperature, feels, code, day) = (live.Name, live.Temperature, live.Feels, live.Code, live.Day);
            else
            {
                string key = city is { } selected ? state.KeyFor(selected) : state.DisplayAutoKey;
                if (!state.TrySnapshot(key, out var snap)) { PreviewNote(Loc.T("暂无天气数据", "No weather data yet")); return; }
                (name, temperature, feels, code, day) = (snap.Name, snap.Temperature, snap.FeelsLike, snap.WeatherCode, snap.IsDay);
            }
            var badge = CompactWeatherBadge.Build(name, temperature, feels, code, day, S.Weather, 1, PanelTheme.Hex("textPrimary"), PanelTheme.Main);
            if (badge is null) { PreviewNote(Loc.T("收起时不显示任何内容", "Nothing shows when collapsed")); return; }
            var capsule = new Border
            {
                Height = 32, CornerRadius = new CornerRadius(PanelTheme.Corner(16)), Padding = new Thickness(14, 4, 14, 4), Child = badge,
                Background = UI.Brush(PanelTheme.Hex("surface")),
                BorderBrush = PanelTheme.RimBrush(PanelTheme.Current),
                BorderThickness = new Thickness(Math.Max(1, PanelTheme.Current.Effects.RimWidth)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                LayoutTransform = new ScaleTransform(1.5, 1.5)
            };
            AutomationProperties.SetName(capsule, Loc.T("收起时的预览", "Collapsed preview"));
            collapsedPreview.Child = capsule;
        }
        FillCollapsedPreview();
        Target.Children.Add(collapsedPreview);
        // 收起时的天气徽标：城市、天气图标、天气名称各一个开关，温度一次选定显示实时、体感还是都不显示。
        SectionTitle(Loc.T("收起时", "When collapsed"));
        Group(
            Toggle(Loc.T("城市", "City"), S.Weather.CompactCity, value => { Change(s => s.Weather.CompactCity = value); FillCollapsedPreview(); }),
            Toggle(Loc.T("天气图标", "Weather icon"), S.Weather.CompactGlyph, value => { Change(s => s.Weather.CompactGlyph = value); FillCollapsedPreview(); }),
            Toggle(Loc.T("点阵天气图标", "Dot-matrix weather icon"), S.Weather.CompactDotGlyph, value => { Change(s => s.Weather.CompactDotGlyph = value); FillCollapsedPreview(); },
                help: Loc.T("收起态使用 7×7 点阵像素图标", "Use crisp 7×7 pixel dot-matrix icons when collapsed")),
            Toggle(Loc.T("天气名称", "Condition"), S.Weather.CompactCondition, value => { Change(s => s.Weather.CompactCondition = value); FillCollapsedPreview(); }),
            // 收起态只放得下一个数字：温度一次选清显示哪种，或干脆不显示，不再分成开关加二选两行。
            MusicChoice(Loc.T("温度", "Temperature"), S.Weather.CompactTemperature ? (S.Weather.CompactFeelsLike ? 2 : 1) : 0,
                [(1, Loc.T("实时温度", "Actual")), (2, Loc.T("体感温度", "Feels like")), (0, Loc.T("不显示", "Hidden"))],
                value => { Change(s => { s.Weather.CompactTemperature = value > 0; s.Weather.CompactFeelsLike = value == 2; }); FillCollapsedPreview(); }));
        SectionTitle(Loc.T("展开时", "When expanded"));
        var dotPreviewPalette = new WeatherDotPalette(PanelTheme.Main);
        var dotPreviewCanvas = new WeatherDotSkyCanvas(dotPreviewPalette);
        var dotPreviewTemp = new PixelTempElement("26°", 2.4, dotPreviewPalette.Primary) { VerticalAlignment = VerticalAlignment.Bottom };
        var dotPreviewCond = new TextBlock { Text = Loc.T("晴间多云", "Partly cloudy"), FontSize = 11.5, FontWeight = FontWeights.Medium, Foreground = dotPreviewPalette.Primary, VerticalAlignment = VerticalAlignment.Bottom };
        var dotPreviewOverlay = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 10, 7), LastChildFill = false, IsHitTestVisible = false };
        DockPanel.SetDock(dotPreviewTemp, Dock.Left);
        DockPanel.SetDock(dotPreviewCond, Dock.Right);
        dotPreviewOverlay.Children.Add(dotPreviewTemp);
        dotPreviewOverlay.Children.Add(dotPreviewCond);
        var dotPreviewLayer = new Grid { ClipToBounds = true };
        dotPreviewLayer.SizeChanged += (_, e) =>
        {
            double r = Math.Max(0, PanelTheme.Corner(dotPreviewPalette.IsCut ? 4 : 10) - 1);
            dotPreviewLayer.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), r, r);
        };
        dotPreviewLayer.Children.Add(dotPreviewCanvas);
        dotPreviewLayer.Children.Add(dotPreviewOverlay);
        var dotPreviewCard = new Border
        {
            Width = 220, Height = 128, CornerRadius = new CornerRadius(10),
            Background = dotPreviewPalette.WellBg, BorderBrush = dotPreviewPalette.WellBorder, BorderThickness = new Thickness(1),
            Child = dotPreviewLayer, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var dotPreviewHost = new Border
        {
            Height = 148, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 12),
            Child = dotPreviewCard,
            Visibility = S.Weather.Style == WeatherViewStyle.DotMatrix ? Visibility.Visible : Visibility.Collapsed
        };
        dotPreviewHost.SetResourceReference(Border.BackgroundProperty, "SettingsInset");
        dotPreviewHost.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        void FillDotPreview()
        {
            bool show = S.Weather.Style == WeatherViewStyle.DotMatrix;
            dotPreviewHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            var pal = new WeatherDotPalette(PanelTheme.Main);
            dotPreviewCard.Background = pal.WellBg;
            dotPreviewCard.BorderBrush = pal.WellBorder;
            var city = state.Selected >= 0 && state.Selected < state.Cities.Count ? state.Cities[state.Selected] : null;
            string key = city is { } selected ? state.KeyFor(selected) : state.DisplayAutoKey;
            WeatherDotKind kind = WeatherDotKind.Partly;
            double localHour = 22.5;
            bool? forceDay = false;
            string tempText = "26°";
            string condText = Loc.T("晴间多云", "Partly cloudy");
            if (state.TrySnapshot(key, out var snap))
            {
                var now = WeatherClock.Now(snap);
                localHour = now.Hour + now.Minute / 60.0;
                forceDay = snap.Current.IsDay;
                kind = WeatherDotSky.FromWmo(snap.WeatherCode, snap.WindKmh, snap.Temperature);
                tempText = snap.Temperature is { } t && double.IsFinite(t) ? $"{t:0}°" : "--";
                condText = snap.WeatherCode is { } c
                    ? (c == 0 && !snap.IsDay ? Loc.T("晴", "Clear") : c is 1 or 2 ? Loc.T("晴间多云", "Partly cloudy") : WeatherVisuals.Condition(c))
                    : "--";
            }
            dotPreviewTemp.Update(tempText, 2.4, pal.Primary);
            dotPreviewCond.Text = condText;
            dotPreviewCond.Foreground = pal.Primary;
            dotPreviewCanvas.SetState(kind, localHour, WeatherDotSky.MoonAge(DateTimeOffset.UtcNow), forceDay, show && S.Weather.DotSkyAnimate, pal);
        }
        FillDotPreview();
        Target.Children.Add(dotPreviewHost);
        Group(
            MusicChoice(Loc.T("天气样式", "Weather style"), (int)S.Weather.Style,
                [((int)WeatherViewStyle.Standard, Loc.T("经典", "Classic")), ((int)WeatherViewStyle.DotMatrix, Loc.T("点阵天空", "Dot matrix"))],
                value => { Resize(s => s.Weather.Style = (WeatherViewStyle)value, DeckPage.Weather); FillDotPreview(); NotifyWeatherSelection(); }),
            Toggle(Loc.T("点阵天空动画", "Dot-matrix sky animation"), S.Weather.DotSkyAnimate,
                value => { Change(s => s.Weather.DotSkyAnimate = value); FillDotPreview(); NotifyWeatherSelection(); },
                help: Loc.T("点阵天空的云、雨、雪、雷电与星月逐帧动效；遵循全局动画设置，隐藏或省电时自动暂停。", "Frame-by-frame dot-matrix sky motion; follows global animation settings and pauses when hidden or in battery saver.")));
        WeatherChipControls();
        LifestyleControls();
        // 更新与请求状态放页尾：城市与来源才是高频改动项，运行状态看一眼就够。
        SectionTitle(Loc.T("更新与数据","Updates and data"));Group(Row(Loc.T("自动更新","Auto update"),TextLine(Loc.T("每 15 分钟","Every 15 minutes"),12,TextSecondary)),Row(Loc.T("离线时","Offline"),TextLine(Loc.T("自动使用本地缓存","Falls back to the local cache"),12,TextSecondary)));
        // 请求与缓存：按用户指定来源请求 + 分域缓存，这里把当天的实际请求量和磁盘占用摆出来，配额一目了然。
        SectionTitle(Loc.T("请求与缓存","Requests and cache"));
        var usage=WeatherCache.Usage();
        Group(Row(Loc.T("今日请求","Requests today"),requestsToday),
              Row(Loc.T("本地缓存","Local cache"),TextLine(Loc.T($"{usage.Count} 项 · {usage.Bytes/1024.0:0} KB（14 天未用自动清理）",$"{usage.Count} entries · {usage.Bytes/1024.0:0} KB (unused entries purged after 14 days)"),12,TextSecondary)));
        void UpdateSnapshots() { Fill(); FillCollapsedPreview(); FillDotPreview(); }

        cityRows.Unloaded+=(_,_)=>{WeatherData.SnapshotChanged -= UpdateSnapshots;WeatherLive.PreviewChanged -= FillCollapsedPreview;HeFengMonitor.Changed -= OnStatusChanged;active=false;lifetime.Cancel();lifetime.Dispose();pending?.Cancel();pending?.Dispose();pending=null;foreach(var cts in fetchCts.Values){cts.Cancel();cts.Dispose();}fetchCts.Clear();locFetch?.Cancel();locFetch?.Dispose();locFetch=null;popup.IsOpen=false;ShowSearching(false);};

        // 添加城市后立即拉取一次天气写入缓存，列表温度随之刷新；未就绪时该行不显示温度，删除或离开页面的请求一律作废。
        HeFengMonitor.Changed += OnStatusChanged;
        WeatherData.SnapshotChanged += UpdateSnapshots;
        WeatherLive.PreviewChanged += FillCollapsedPreview;

        async Task RefreshCityWeatherAsync(City? cityToLoad)
        {
            // 只取消同一目标的旧请求：添加 B 不会掐掉还在加载的 A，删除城市则直接作废它的在途请求。
            bool locating = cityToLoad is null;
            if (locating) { locationVersion++; locFetch?.Cancel(); locFetch?.Dispose(); }
            else if (fetchCts.TryGetValue(cityToLoad!, out var old)) { old.Cancel(); old.Dispose(); fetchCts.Remove(cityToLoad!); }
            using var request = new CancellationTokenSource();
            if (locating) locFetch = request; else fetchCts[cityToLoad!] = request;
            var token = request.Token;
            var sourceId = state.Schedule.SourceFor(cityToLoad);
            try
            {
                var city = cityToLoad ?? await WeatherData.LocateAsync(state.Schedule, token);
                if (city is null) return;
                var snapshot = await WeatherData.CurrentAsync(city, state.Schedule, sourceId, token, cityToLoad);
                if (!active || token.IsCancellationRequested || sourceId != state.Schedule.SourceFor(cityToLoad)
                    || (cityToLoad is not null && !state.Cities.Contains(cityToLoad))) return;
                if (locating) { state.LocatedCity = city; autoName = city.Name; }
                var key = WeatherData.CacheKey(city, sourceId);
                if (WeatherData.HasWeather(snapshot)) WeatherData.SaveSnapshot(key, snapshot, locating ? key : null);
            }
            catch { }
            finally
            {
                UpdateCounters();
                if (locating) { if (ReferenceEquals(locFetch, request)) locFetch = null; }
                else if (fetchCts.TryGetValue(cityToLoad!, out var current) && ReferenceEquals(current, request)) fetchCts.Remove(cityToLoad!);
            }
        }
    }
    // 排版区标题沿用「显示的内容/页面顺序」一档的样式：13px 主色半粗，比通用小节标题更醒目。
    private void ChipSectionTitle(string title, FrameworkElement? action = null, double top = 0)
    {
        var label = TextLine(title, 13, TextPrimary, FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel { Margin = new Thickness(0, top, 0, 10) };
        if (action is not null) { DockPanel.SetDock(action, Dock.Right); action.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(action); }
        row.Children.Add(label);
        Target.Children.Add(row);
    }

    // 天气选择胶囊：用各项自己的图标，不复用监控页的角色圆点胶囊。
    private ToggleButton WeatherPickChip(UIElement icon, string name, string help)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(icon);
        content.Children.Add(new TextBlock { Text = name, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var chip = new ToggleButton { Style = (Style)FindResource("SettingsPickChip"), Content = content, Margin = new Thickness(0, 0, 8, 8), ToolTip = help };
        AutomationProperties.SetName(chip, Loc.T("显示 ", "Show: ") + name);
        AutomationProperties.SetHelpText(chip, help);
        return chip;
    }

    private void WeatherChipControls()
    {
        ChipSectionTitle(Loc.T("实况信息", "Current conditions"));
        var grid = new UniformGrid { Rows = 2, Columns = 6 };
        var hint = Loc.T("点击显示或隐藏，拖动调整顺序。", "Click to show or hide. Drag to reorder.");
        Target.Children.Add(grid);
        void Draw()
        {
            grid.Children.Clear();
            // 设置页是固定开关矩阵：隐藏只改选中态，不按可见性重排，也不借用主页的跨行补齐逻辑。
            foreach (var item in S.Weather.Chips)
            {
                var label = item.Metric switch
                {
                    WeatherMetric.Wind => Loc.T("风速", "Wind"), WeatherMetric.Feels => Loc.T("体感", "Feels like"),
                    WeatherMetric.Humidity => Loc.T("湿度", "Humidity"), WeatherMetric.Gust => Loc.T("阵风", "Gusts"),
                    WeatherMetric.DewPoint => Loc.T("露点", "Dew point"), WeatherMetric.Celestial => Loc.T("天文", "Astronomy"),
                    WeatherMetric.Precip => Loc.T("降水", "Precipitation"), WeatherMetric.Pressure => Loc.T("气压", "Pressure"),
                    WeatherMetric.Aqi => Loc.T("空气", "Air"), WeatherMetric.Cloud => Loc.T("云量", "Cloud"),
                    WeatherMetric.Visibility => Loc.T("能见度", "Visibility"), _ => Loc.T("紫外线", "UV")
                };
                var icon = new WeatherMetaIcon(WeatherVisuals.MetricKind(item.Metric), WeatherVisuals.MetricInk(item.Metric))
                { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
                var chip = WeatherPickChip(icon, label, hint);
                chip.IsChecked = item.Visible;
                chip.Tag = item.Metric;
                chip.RenderTransform = new TranslateTransform();
                chip.Click += (_, _) => Resize(settings =>
                {
                    var chips = settings.Weather.Chips;
                    int index = chips.FindIndex(c => c.Metric == item.Metric);
                    chips[index] = chips[index] with { Visible = chip.IsChecked == true };
                }, DeckPage.Weather);
                // 拖拽已经改好 grid.Children，直接按当前顺序存回去即可，不要再按可见性重排。
                AttachWeatherChipDrag(chip, grid, () => Resize(settings =>
                {
                    var chips = settings.Weather.Chips.ToDictionary(c => c.Metric);
                    settings.Weather.Chips = grid.Children.Cast<ToggleButton>().Select(c => chips[(WeatherMetric)c.Tag]).ToList();
                }, DeckPage.Weather));
                grid.Children.Add(chip);
            }
        }
        Draw();
    }

    private void LifestyleControls()
    {
        ChipSectionTitle(Loc.T("生活指数", "Lifestyle indices"), top: 16);
        static string Label(LifestyleIndex type) => type switch
        {
            LifestyleIndex.Sport => Loc.T("运动", "Sport"),
            LifestyleIndex.CarWash => Loc.T("洗车", "Car wash"),
            LifestyleIndex.Clothing => Loc.T("穿衣", "Clothing"),
            LifestyleIndex.Fishing => Loc.T("钓鱼", "Fishing"),
            LifestyleIndex.Ultraviolet => Loc.T("紫外线", "UV"),
            LifestyleIndex.Travel => Loc.T("旅游", "Travel"),
            LifestyleIndex.Pollen => Loc.T("花粉过敏", "Pollen"),
            LifestyleIndex.Comfort => Loc.T("舒适度", "Comfort"),
            LifestyleIndex.ColdRisk => Loc.T("感冒", "Cold risk"),
            LifestyleIndex.AirDispersion => Loc.T("空气扩散", "Air dispersion"),
            LifestyleIndex.AirConditioning => Loc.T("空调开启", "Air conditioning"),
            LifestyleIndex.Sunglasses => Loc.T("太阳镜", "Sunglasses"),
            LifestyleIndex.Makeup => Loc.T("化妆", "Makeup"),
            LifestyleIndex.DryingClothes => Loc.T("晾晒", "Drying clothes"),
            LifestyleIndex.Traffic => Loc.T("交通", "Traffic"),
            LifestyleIndex.SunProtection => Loc.T("防晒", "Sun protection"),
            _ => type.ToString()
        };
        var grid = new UniformGrid { Rows = 8, Columns = 2 };
        Target.Children.Add(grid);
        void SaveLayout() => Resize(settings => settings.Weather.LifestyleIndices = grid.Children.Cast<ToggleButton>()
            .Select(button => new LifestyleSlot((LifestyleIndex)button.Tag, button.IsChecked == true)).ToList(), DeckPage.Weather);
        foreach (var slot in S.Weather.LifestyleIndices)
        {
            var icon = new TextBlock { Text = WeatherVisuals.LifestyleIcon(slot.Type), FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI Symbol"),
                FontSize = 14, Width = 18, VerticalAlignment = VerticalAlignment.Center };
            var chip = WeatherPickChip(icon, Label(slot.Type), Loc.T("点击显示或隐藏，拖动调整顺序", "Click to show or hide. Drag to reorder."));
            chip.Tag = slot.Type;
            chip.IsChecked = slot.Visible;
            chip.RenderTransform = new TranslateTransform();
            chip.Click += (_, _) => SaveLayout();
            AttachWeatherChipDrag(chip, grid, SaveLayout);
            grid.Children.Add(chip);
        }
    }

    private static void AttachWeatherChipDrag(ToggleButton chip, UniformGrid grid, Action saveOrder)
    {
        Point? press = null;
        bool dragging = false;
        int from = 0, target = 0;
        Point Slot(int i) => new((i % grid.Columns) * grid.ActualWidth / grid.Columns,
                                 (i / grid.Columns) * grid.ActualHeight / grid.Rows);
        static void Offset(UIElement element, Vector delta, bool glide)
        {
            var transform = (TranslateTransform)element.RenderTransform;
            void Set(System.Windows.DependencyProperty property, double value)
            {
                double start = (double)transform.GetValue(property);
                transform.BeginAnimation(property, null);
                transform.SetValue(property, value);
                if (glide && Soft.Enabled && Math.Abs(start-value) > .1)
                    transform.BeginAnimation(property, new DoubleAnimation(start,value,TimeSpan.FromMilliseconds(Soft.Choose))
                        { EasingFunction=Soft.Out, FillBehavior=FillBehavior.Stop });
            }
            Set(TranslateTransform.XProperty,delta.X);
            Set(TranslateTransform.YProperty,delta.Y);
        }
        void Finish(bool commit)
        {
            press = null;
            if (!dragging) return;
            dragging = false;
            if (chip.IsMouseCaptured) chip.ReleaseMouseCapture();
            Panel.SetZIndex(chip,0);
            var positions = grid.Children.Cast<UIElement>().Select((c,i) =>
                (c, pos: Slot(i) + new Vector(((TranslateTransform)c.RenderTransform).X, ((TranslateTransform)c.RenderTransform).Y))).ToArray();
            if (commit && from != target)
            {
                if (from / grid.Columns != target / grid.Columns)
                {
                    var other = grid.Children[target];
                    grid.Children.RemoveAt(target);
                    grid.Children.Remove(chip);
                    if (from < target) { grid.Children.Insert(from,other); grid.Children.Insert(target,chip); }
                    else { grid.Children.Insert(target,chip); grid.Children.Insert(from,other); }
                }
                else
                {
                    grid.Children.RemoveAt(from);
                    grid.Children.Insert(target,chip);
                }
            }
            if (commit && from != target) saveOrder();
            foreach (var (c,pos) in positions)
            {
                Offset(c,pos-Slot(grid.Children.IndexOf(c)),false);
                Offset(c,new Vector(),true);
            }

        }
        chip.PreviewMouseLeftButtonDown += (_,e) => press=e.GetPosition(grid);
        chip.PreviewMouseMove += (_,e) =>
        {
            if (press is not Point start || e.LeftButton != MouseButtonState.Pressed) return;
            var delta=e.GetPosition(grid)-start;
            if (!dragging)
            {
                if (Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance) return;
                from=target=grid.Children.IndexOf(chip);
                dragging=true;
                Panel.SetZIndex(chip,2);
            }
            Offset(chip,delta,false);
            var center=Slot(from)+delta;
            int column=Math.Clamp((int)Math.Floor(center.X*grid.Columns/grid.ActualWidth+.5),0,grid.Columns-1);
            int row=Math.Clamp((int)Math.Floor(center.Y*grid.Rows/grid.ActualHeight+.5),0,grid.Rows-1);
            int next=Math.Min(grid.Children.Count-1,row*grid.Columns+column);
            if (next==target) return;
            target=next;
            for(int i=0;i<grid.Children.Count;i++)
            {
                if(i==from) continue;
                int slot = from / grid.Columns != target / grid.Columns
                    ? (i == target ? from : i)
                    : i>from && i<=target ? i-1 : i<from && i>=target ? i+1 : i;
                Offset(grid.Children[i],Slot(slot)-Slot(i),true);
            }
        };
        chip.PreviewMouseLeftButtonUp += (_,e) =>
        {
            if (dragging) e.Handled=true;
            Finish(true);
        };
        chip.LostMouseCapture += (_,_) => Finish(false);
        chip.PreviewKeyDown += (_,e) => { if(dragging && e.Key==Key.Escape){Finish(false);e.Handled=true;} };
    }

    private void WeatherSizeControls()
    {
        bool dot = S.Weather.Style == WeatherViewStyle.DotMatrix;
        var dimensions = new Grid { Margin = new Thickness(0, 8, 0, 0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width = Dimension(Loc.T("宽度", "Width"), dot ? S.WeatherDotWidth : S.WeatherWidth, 440, 1200,
            value => Resize(s => { if (s.Weather.Style == WeatherViewStyle.DotMatrix) s.WeatherDotWidth = value; else s.WeatherWidth = value; }, DeckPage.Weather));
        width.Margin = new Thickness(0, 0, 20, 0); dimensions.Children.Add(width);
        var height = Dimension(Loc.T("高度", "Height"), dot ? S.WeatherDotHeight : S.WeatherHeight, 140, 400,
            value => Resize(s => { if (s.Weather.Style == WeatherViewStyle.DotMatrix) s.WeatherDotHeight = value; else s.WeatherHeight = value; }, DeckPage.Weather));
        height.Margin = new Thickness(20, 0, 0, 0); Grid.SetColumn(height, 1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
    }
}
