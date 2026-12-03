using System.Net.Http;
using BrimDeck.Core;
using static PlaceRecorded;

// The city search and the names of located places, from the services' answers recorded on 2026-11-30 (PlaceRecorded). Nothing
// here reaches the network: the search's requests go to a stand-in that answers with those recordings and notes what was asked.
static class PlaceSearchTests
{
    private static string[] Names(IEnumerable<Place> places) => [.. places.Select(place => place.Name)];

    public static async Task Run(Action<string, bool> check)
    {
        Results(check);
        await Requests(check);
        Located(check);
    }

    private static void Results(Action<string, bool> check)
    {
        // "杭州": the city alone up top, chosen from the start; its districts under the line, then its counties and county-level
        // cities, each in Xiaomi's order (画板“设置 2”). 江干区 lies at 钱塘区's very position and goes; the streets of other places
        // whose names only contain "杭州" (杭州道街道 in 天津) are not listed when a place of that name is.
        var hangzhou = PlaceSearch.Merge("杭州", PlaceSearch.ParseXiaomi(XiaomiHangzhou), PlaceSearch.ParseWeatherCn(WeatherCnHangzhou));
        check("Place search: 杭州 shows 杭州市 alone, a city of 浙江省", hangzhou.Places.Count == 1 && hangzhou.Places[0] is { Name: "杭州市", Kind: PlaceKind.City, AboveLine: "浙江省" });
        check("Place search: a city's districts lie below it, the districts first, each kind in the source's order, 江干区 left out",
            Names(hangzhou.Below).SequenceEqual(["临平区", "萧山区", "余杭区", "临安区", "富阳区", "上城区", "西湖区", "滨江区", "下城区", "钱塘区", "拱墅区", "桐庐县", "淳安县", "建德市"]));
        check("Place search: a city keeps its number and is saved with its levels", hangzhou.Places[0].ToCity() is { Name: "杭州市 · 浙江省 · 中国", LocationId: "101210101", CountryCode: "CN", Latitude: 30.319 });

        // "余杭": the county, then the street of that name; the county's other towns and streets below, at the county's position
        // (画板“设置 3”). China Weather's own entry for the county (no position) is not listed.
        var towns = PlaceSearch.ParseWeatherCn(WeatherCnYuhang);
        check("China Weather: only towns and streets, each with its county's number and name", towns.Count == 19 && towns.All(town => town.CountyCode == "101210106" && town.CountyName == "余杭")
            && towns[0] is { Name: "百丈镇", Kind: PlaceKind.Town } && towns[1] is { Name: "仓前街道", Kind: PlaceKind.Street });
        var yuhang = PlaceSearch.Merge("余杭", PlaceSearch.ParseXiaomi(XiaomiYuhang), towns);
        check("Place search: 余杭 finds 余杭区 and 余杭街道, the county first", Names(yuhang.Places).SequenceEqual(["余杭区", "余杭街道"])
            && yuhang.Places[0].AboveLine == "浙江省 · 杭州市" && yuhang.Places[1].AboveLine == "浙江省 · 杭州市 · 余杭区");
        check("Place search: a county's towns and streets lie below it, at the county's position",
            Names(yuhang.Below).SequenceEqual(["百丈镇", "仓前街道", "崇贤街道", "东湖街道", "黄湖镇", "良渚街道", "临平街道", "鸬鸟镇", "南苑街道", "瓶窑镇", "乔司街道", "仁和街道", "塘栖镇", "五常街道", "闲林街道", "星桥街道", "运河街道", "中泰街道"])
            && yuhang.Below.All(place => place.Latitude == 30.274 && place.Longitude == 119.979));
        var wuchangStreet = yuhang.Below.First(place => place.Name == "五常街道");
        check("Place search: a street is saved with its levels and its county's number", wuchangStreet.Kind == PlaceKind.Street
            && wuchangStreet.ToCity() is { Name: "五常街道 · 余杭区 · 杭州市 · 浙江省 · 中国", LocationId: "101210106" });

        // "东莞": 东莞市, then 山东's 东莞镇 with what China Weather says of it; 东莞市 has no counties, so its towns lie below. The
        // museum, the industrial park and 东莞生态园 are not places to add.
        var dongguan = PlaceSearch.Merge("东莞", PlaceSearch.ParseXiaomi(XiaomiDongguan), PlaceSearch.ParseWeatherCn(WeatherCnDongguan));
        check("Place search: 东莞 finds 东莞市 first, then 东莞镇 of 莒县", Names(dongguan.Places).SequenceEqual(["东莞市", "东莞镇"])
            && dongguan.Places[0] is { Kind: PlaceKind.City, AboveLine: "广东省" } && dongguan.Places[1] is { Kind: PlaceKind.Town, AboveLine: "山东省 · 莒县", Latitude: null });
        check("Place search: a city without counties has its towns below; no museum, park or industrial park",
            dongguan.Below.Count == 15 && dongguan.Below[0].Name == "茶山镇" && dongguan.Below.All(place => place.Name.EndsWith('镇') || place.Name.EndsWith("街道")));

        // "五常": Xiaomi knows only 黑龙江's 五常市, and China Weather's twenty answers are its towns, 五常镇 among them.
        var wuchang = PlaceSearch.Merge("五常", PlaceSearch.ParseXiaomi(XiaomiWuchang), PlaceSearch.ParseWeatherCn(WeatherCnWuchang));
        check("Place search: 五常 finds 五常市 (a county-level city) and 五常镇; 山河屯林业局 is not a place",
            Names(wuchang.Places).SequenceEqual(["五常市", "五常镇"]) && wuchang.Places[0].Kind == PlaceKind.County && wuchang.Below.Count == 17 && !wuchang.Below.Any(place => place.Name.Contains("林业局")));

        // "伦敦": Xiaomi's names abroad, the state left out where it is the name, the country at the right.
        var london = PlaceSearch.Merge("伦敦", PlaceSearch.ParseXiaomi(XiaomiLondon), []);
        check("Place search abroad in Chinese: the Londons, the state where it is not the name; 伦敦科尔尼 only contains the words",
            london.Places.Count == 4 && london.Places[0] is { Name: "伦敦", AboveLine: "", Country: "英国", Kind: PlaceKind.Abroad } && london.Places[1].AboveLine == "安大略省"
            && london.Below.Count == 0 && london.Places[0].ToCity().Name == "伦敦 · 英国" && london.Places[0].ToCity().LocationId == "");

        // "London": Open-Meteo in English, in its order; the small places of the name (Arkansas 1,046, Texas 180) left out.
        var english = PlaceSearch.Merge("London", PlaceSearch.ParseOpenMeteo(OpenMeteoLondon, out bool mainland), []);
        check("Place search in English: Open-Meteo's Londons in its order, the villages left out", !mainland
            && english.Places.Select(place => place.Above.FirstOrDefault()).SequenceEqual(["England", "Ontario", "Ohio", "Kentucky"])
            && english.Places[0].ToCity() is { Name: "London · England · United Kingdom", CountryCode: "GB", TimeZoneId: "Europe/London" });
        PlaceSearch.ParseOpenMeteo(OpenMeteoHangzhou, out bool pinyin);
        check("Place search in English: the mainland's places are not taken from Open-Meteo", pinyin && PlaceSearch.ParseOpenMeteo(OpenMeteoHangzhou, out _).Count == 0);
        check("Levels in English go from the smallest, with commas", new Place("Yuhang", ["Zhejiang", "Hangzhou"], "China", PlaceKind.County, 30.27, 119.98).AboveLine == "Hangzhou, Zhejiang");
        // Not recorded: two places of China Weather's form that are not administrative (from a search for "深圳", as 64763705 tests).
        check("China Weather: an airport or an industrial zone is no town", PlaceSearch.ParseWeatherCn("""([{"ref":"101280601029~guangdong~深圳市宝安国际机场~x~宝安~baoan~0755~518000~guangdong~广东"},{"ref":"101280601030~guangdong~深圳市大工业区~x~坪山~pingshan~0755~518000~guangdong~广东"}])""").Count == 0);
        check("Xiaomi in English: a city listed under its own name is a city", PlaceSearch.ParseXiaomi(XiaomiHangzhouLatin)[0] is { Name: "Hangzhou", Kind: PlaceKind.City, AboveLine: "Zhejiang", Code: "101210101" });

        check("Provinces by their full names", PlaceSearch.Province("浙江") == "浙江省" && PlaceSearch.Province("广西") == "广西壮族自治区" && PlaceSearch.Province("上海") == "上海市"
            && PlaceSearch.Province("香港") == "香港特别行政区" && PlaceSearch.Province("Zhejiang") == "Zhejiang");
        check("Words with a Chinese character go to China's services", PlaceSearch.Chinese("五常") && !PlaceSearch.Chinese("London") && !PlaceSearch.Chinese("hangzhou"));
        check("China Weather answers twenty at most: its answers for 五常 and 东莞 are cut, for 五常街道 and 深圳 they are all there is",
            PlaceSearch.WeatherCnCount(WeatherCnWuchang) == 20 && PlaceSearch.WeatherCnCount(WeatherCnDongguan) == 20 && PlaceSearch.WeatherCnCount(WeatherCnWuchangStreet) == 1 && PlaceSearch.WeatherCnCount(WeatherCnShenzhen) == 0);
        check("China Weather is asked again only when its answer was cut at twenty, no town of it bears the words and they have no ending of their own",
            !PlaceSearch.WantsTowns("余杭", towns, 20) && PlaceSearch.WantsTowns("五常", PlaceSearch.ParseWeatherCn(WeatherCnDongguan), 20)
            && !PlaceSearch.WantsTowns("五常", [], 0) && !PlaceSearch.WantsTowns("五常", PlaceSearch.ParseWeatherCn(WeatherCnDongguan), 19)
            && !PlaceSearch.WantsTowns("五常街道", [], 20) && !PlaceSearch.WantsTowns("东莞市", [], 20) && !PlaceSearch.WantsTowns("London", [], 20));

        // "深圳": 深圳市 first, its districts below; Xiaomi's 深圳村 of 桃园市 keeps its own name and comes last; China Weather has nothing.
        var shenzhen = PlaceSearch.Merge("深圳", PlaceSearch.ParseXiaomi(XiaomiShenzhen), PlaceSearch.ParseWeatherCn(WeatherCnShenzhen));
        check("Place search: 深圳 finds 深圳市 first, then the village 深圳村 under its own name, last",
            Names(shenzhen.Places).SequenceEqual(["深圳市", "深圳村"]) && shenzhen.Places[0] is { Kind: PlaceKind.City, AboveLine: "广东省" }
            && shenzhen.Places[1] is { AboveLine: "桃园市", Country: "中国台湾" } && !shenzhen.Places.Concat(shenzhen.Below).Any(place => place.Name == "深圳"));
        check("Place search: 深圳市's districts lie below it", Names(shenzhen.Below).SequenceEqual(["罗湖区", "福田区", "南山区", "龙岗区", "盐田区", "坪山区", "龙华区", "宝安区", "光明区"]));

        // A province: by its short name or in full; not a municipality, Hong Kong, Macau or Taiwan, and not a city of its name.
        check("Provinces typed", PlaceSearch.ProvinceOf("黑龙江") == "黑龙江" && PlaceSearch.ProvinceOf(" 黑龙江省 ") == "黑龙江" && PlaceSearch.ProvinceOf("广西壮族自治区") == "广西"
            && PlaceSearch.ProvinceOf("内蒙古") == "内蒙古" && PlaceSearch.ProvinceOf("北京") is null && PlaceSearch.ProvinceOf("香港") is null && PlaceSearch.ProvinceOf("台湾") is null
            && PlaceSearch.ProvinceOf("吉林市") is null && PlaceSearch.ProvinceOf("黑龙") is null && PlaceSearch.ProvinceOf("Zhejiang") is null);
        var regions = PlaceSearch.ParseRegions(WeatherCnRegions);
        check("China Weather's list: each province's cities in its order, by the number of the city's own entry",
            regions["黑龙江"].Count == 13 && regions["黑龙江"][0] == ("哈尔滨", "101050101") && regions["黑龙江"].Contains(("七台河", "101051002")) && regions["北京"] is [("北京", "101010100")]
            && PlaceSearch.ParseRegions("var city_data = ;").Count == 0 && PlaceSearch.ParseRegions(null).Count == 0);
        var heilongjiang = PlaceSearch.ProvinceResults("黑龙江", regions["黑龙江"], PlaceResults.None);
        check("Place search: a province up top, its cities below with China Weather's names, to be looked up when added",
            heilongjiang.Places is [{ Name: "黑龙江省", Kind: PlaceKind.Province, AboveLine: "" }] && heilongjiang.Below.Count == 13
            && heilongjiang.Below[0] is { Name: "哈尔滨", Kind: PlaceKind.City, Code: "101050101", AboveLine: "黑龙江省", Latitude: null });
        var jilin = PlaceSearch.ProvinceResults("吉林", [("长春", "101060101"), ("吉林", "101060201")], PlaceSearch.Merge("吉林", PlaceSearch.ParseXiaomi(XiaomiHarbin.Replace("哈尔滨", "吉林")), []));
        check("Place search: a province first, then a city of its name", Names(jilin.Places).SequenceEqual(["吉林省", "吉林市"]) && Names(jilin.Below).SequenceEqual(["长春", "吉林"]));
        check("A province's city by its number among Xiaomi's places: the city of the prefecture; else the place of the number; else the first of the prefecture",
            PlaceSearch.CityOf("101050101", "哈尔滨", PlaceSearch.ParseXiaomi(XiaomiHarbin))?.Name == "哈尔滨市"
            && PlaceSearch.CityOf("101050701", "大兴安岭", PlaceSearch.ParseXiaomi(XiaomiDaxinganling))?.Name == "大兴安岭区"
            && PlaceSearch.CityOf("101050799", "大兴安岭", PlaceSearch.ParseXiaomi(XiaomiDaxinganling))?.Name == "大兴安岭区"
            && PlaceSearch.CityOf("101060201", "吉林", PlaceSearch.ParseXiaomi(XiaomiHarbin)) is null);
    }

    // A stand-in for the network: what each address is answered with, and the addresses asked for in order.
    private sealed class Net
    {
        public readonly List<string> Asked = [];
        public Func<string, HttpResult> Answer = _ => new("[]", 200);
        // Answers that come back later, as the network's do (the gate's refusal comes back at once).
        public bool Later;
        public PlaceFinder Finder() => new(async (source, url, decorate, token) =>
        {
            Asked.Add(Uri.UnescapeDataString(url));
            var answer = Answer(Uri.UnescapeDataString(url));
            if (Later && answer.Status != 0) await Task.Yield();
            return answer;
        });
    }

    private static async Task Requests(Action<string, bool> check)
    {
        static HttpResult Ok(string body) => new(body, 200);
        var net = new Net { Answer = url => url.Contains("xiaomi") ? Ok(url.Contains("余杭") ? XiaomiYuhang : "[]") : Ok(url.Contains("余杭") ? WeatherCnYuhang : "([])") };
        var finder = net.Finder();
        var yuhang = await finder.SearchAsync("余杭", CancellationToken.None);
        check("Search: one request to each service when China Weather's answers hold a town of the words", net.Asked.Count == 2 && !yuhang.Unavailable && yuhang.Results.Places.Count == 2);
        await finder.SearchAsync(" 余杭 ", CancellationToken.None);
        check("Search: the same words are answered from what was kept", net.Asked.Count == 2);

        // China Weather's twenty answers for "五常" are another place's towns: "五常街道" is asked for next, and found.
        net = new Net { Answer = url => url.Contains("xiaomi") ? Ok(XiaomiWuchang) : url.EndsWith("五常街道") ? Ok(WeatherCnWuchangStreet) : Ok(WeatherCnDongguan) };
        var street = await net.Finder().SearchAsync("五常", CancellationToken.None);
        check("Search: \"<words>街道\" is asked for when no town bears the words, and the search stops once one does",
            net.Asked.Count == 3 && net.Asked[2].EndsWith("cityname=五常街道") && street.Results.Places.Any(place => place.Name == "五常街道" && place.AboveLine == "浙江省 · 余杭"));
        net = new Net { Answer = url => url.Contains("xiaomi") ? Ok(XiaomiWuchang) : url.EndsWith("cityname=五常") ? Ok(WeatherCnDongguan) : Ok("([])") };
        await net.Finder().SearchAsync("五常", CancellationToken.None);
        check("Search: then \"<words>镇\", and no more", net.Asked.Count == 4 && net.Asked[2].EndsWith("五常街道") && net.Asked[3].EndsWith("五常镇"));
        net = new Net { Answer = url => url.Contains("xiaomi") ? Ok(XiaomiShenzhen) : Ok(WeatherCnShenzhen) };
        var shenzhen = await net.Finder().SearchAsync("深圳", CancellationToken.None);
        check("Search: an answer of China Weather's that is not cut (深圳: none) is all there is, and nothing more is asked",
            net.Asked.Count == 2 && shenzhen.Results.Places[0].Name == "深圳市");
        net = new Net { Answer = url => url.Contains("xiaomi") ? Ok(XiaomiLondon) : Ok("([])") };
        await net.Finder().SearchAsync("伦敦", CancellationToken.None);
        check("Search: a place abroad in Chinese asks each service once", net.Asked.Count == 2);
        net = new Net();
        await net.Finder().SearchAsync("五常街道", CancellationToken.None);
        check("Search: words with an ending of their own are not asked for again", net.Asked.Count == 2);

        // A service that refuses: the search says it is unavailable, asks nothing more and keeps nothing.
        net = new Net { Later = true, Answer = url => url.Contains("xiaomi") ? new(null, 429) : Ok(WeatherCnYuhang) };
        finder = net.Finder();
        var refused = await finder.SearchAsync("余杭", CancellationToken.None);
        check("Search: Xiaomi refusing makes the search unavailable, without asking again", refused.Unavailable && net.Asked.Count == 2);
        net.Answer = url => url.Contains("xiaomi") ? Ok(XiaomiYuhang) : Ok(WeatherCnYuhang);
        check("Search: an unavailable answer is not kept", !(await finder.SearchAsync("余杭", CancellationToken.None)).Unavailable && net.Asked.Count == 4);
        net = new Net { Later = true, Answer = url => url.Contains("xiaomi") ? new(null, 0) : Ok(WeatherCnYuhang) };
        var paused = await net.Finder().SearchAsync("余杭", CancellationToken.None);
        check("Search: while the gate pauses Xiaomi, China Weather is not asked", paused.Unavailable && net.Asked.Count == 1);
        net = new Net { Later = true, Answer = url => url.Contains("xiaomi") ? Ok(XiaomiYuhang) : new(null, 403) };
        finder = net.Finder();
        var townless = await finder.SearchAsync("余杭", CancellationToken.None);
        check("Search: China Weather refusing leaves out only the towns", !townless.Unavailable && Names(townless.Results.Places).SequenceEqual(["余杭区"]) && net.Asked.Count == 2);
        net.Answer = url => url.Contains("xiaomi") ? Ok(XiaomiYuhang) : Ok(WeatherCnYuhang);
        var whole = await finder.SearchAsync("余杭", CancellationToken.None);
        check("Search: an answer without China Weather's towns is not kept", net.Asked.Count == 4 && whole.Results.Places.Count == 2);

        // Latin words: Open-Meteo alone; Xiaomi for the mainland's places it names in pinyin, and in its stead when it fails.
        net = new Net { Answer = url => url.Contains("open-meteo") ? Ok(OpenMeteoLondon) : Ok(XiaomiLondonLatin) };
        var english = await net.Finder().SearchAsync("London", CancellationToken.None);
        check("Search in English: Open-Meteo only", net.Asked.Count == 1 && net.Asked[0].Contains("language=en") && english.Results.Places.Count == 4);
        net = new Net { Answer = url => url.Contains("open-meteo") ? new(null, 503) : Ok(XiaomiLondonLatin) };
        var fallback = await net.Finder().SearchAsync("London", CancellationToken.None);
        check("Search in English: Xiaomi stands in for Open-Meteo, only its places of the name",
            net.Asked.Count == 2 && net.Asked[1].Contains("locale=en_us") && fallback.Results.Places.Count > 0 && fallback.Results.Places.All(place => place.Name == "London") && !fallback.Results.Places.Any(place => place.Name == "Siguel"));
        net = new Net { Answer = url => url.Contains("open-meteo") ? Ok(OpenMeteoHangzhou) : Ok(XiaomiHangzhouLatin) };
        var pinyin = await net.Finder().SearchAsync("hangzhou", CancellationToken.None);
        check("Search in pinyin: the mainland's city from Xiaomi, with its number", net.Asked.Count == 2 && pinyin.Results.Places is [{ Name: "Hangzhou", Code: "101210101", Kind: PlaceKind.City }]);

        // A town whose county was not among the places: the county is looked up when it is added.
        net = new Net { Answer = url => Ok(url.Contains("name=余杭") ? XiaomiYuhang : "[]") };
        var lone = PlaceSearch.ParseWeatherCn(WeatherCnWuchangStreet)[0];
        var ready = await net.Finder().ResolveAsync(lone, CancellationToken.None);
        check("Adding a town: its county's position and city from Xiaomi's search for the county", lone.Latitude is null && ready is { Latitude: 30.274, AboveLine: "浙江省 · 杭州市 · 余杭区" } && net.Asked.Count == 1);

        // A province: China Weather's list asked for alongside, once while the app runs; no town of the province's name is looked for.
        net = new Net { Answer = url => url.Contains("city.js") ? Ok(WeatherCnRegions) : url.Contains("xiaomi") ? Ok(url.Contains("name=哈尔滨") ? XiaomiHarbin : "[]") : Ok(WeatherCnWuchang) };
        finder = net.Finder();
        var province = await finder.SearchAsync("黑龙江省", CancellationToken.None);
        check("Search for a province: Xiaomi, China Weather's search and its list, nothing more", net.Asked.Count == 3 && net.Asked.Count(url => url.Contains("city.js")) == 1
            && province.Results.Places[0] is { Name: "黑龙江省", Kind: PlaceKind.Province } && province.Results.Below.Count == 13);
        await finder.SearchAsync("黑龙江", CancellationToken.None);
        check("Search for a province: the list is asked for once", net.Asked.Count == 5 && net.Asked.Count(url => url.Contains("city.js")) == 1);
        var harbin = await finder.ResolveAsync(province.Results.Below[0], CancellationToken.None);
        check("Adding a province's city: Xiaomi's city of its number, with its full name and position",
            harbin is { Name: "哈尔滨市", AboveLine: "黑龙江省", Latitude: 45.758 } && harbin.ToCity() is { Name: "哈尔滨市 · 黑龙江省 · 中国", LocationId: "101050101" });
        net = new Net { Answer = url => url.Contains("city.js") ? new(null, 404) : url.Contains("xiaomi") ? Ok("[]") : Ok("([])") };
        finder = net.Finder();
        var listless = await finder.SearchAsync("黑龙江", CancellationToken.None);
        check("Search for a province without China Weather's list: no province, and not kept", listless.Results.Places.Count == 0 && !listless.Unavailable
            && (await finder.SearchAsync("黑龙江", CancellationToken.None)) is not null && net.Asked.Count == 6);
    }

    private static void Located(Action<string, bool> check)
    {
        var seattle = PlaceSearch.ParseBigDataCloud(BigDataCloudSeattle);
        check("BigDataCloud: the city in simplified characters, its state and its country", seattle is { City: "西雅图", Subdivision: "华盛顿州", Country: "美国", CountryCode: "US" }
            && PlaceSearch.AbroadName(seattle) == "西雅图 · 华盛顿州 · 美国");
        check("BigDataCloud: a state of the city's name is left out", PlaceSearch.AbroadName(new("New York City", "New York", "United States of America", "US", [])) == "New York City · United States of America");
        var wuchang = PlaceSearch.ParseBigDataCloud(BigDataCloudWuchang)!;
        check("BigDataCloud in the mainland: the levels by number, in simplified characters", wuchang.CountryCode == "CN" && wuchang.Levels[6] == "余杭区" && wuchang.Levels[8] == "五常街道");
        var xiaomi = PlaceSearch.ParseXiaomi(XiaomiReverseYuhang)[0];
        check("Xiaomi at a position: the county without its ending", xiaomi is { Name: "余杭", Code: "101210106", AboveLine: "浙江省 · 杭州" });
        var precise = PlaceSearch.MainlandNames(xiaomi, wuchang, true);
        check("Located in the mainland: the street, the county and the city in full when both services name the same county",
            !precise.Unsure && precise.Levels.SequenceEqual(["五常街道", "余杭区", "杭州市", "浙江省"]));
        check("Located in the mainland to the city only", PlaceSearch.MainlandNames(xiaomi, wuchang, false).Levels.SequenceEqual(["杭州市", "浙江省"]));
        var alone = PlaceSearch.MainlandNames(xiaomi, null, true);
        check("Located in the mainland without BigDataCloud: no street, and the names are to be looked up", alone.Unsure && alone.Levels.SequenceEqual(["余杭", "杭州", "浙江省"])
            && PlaceSearch.MainlandNames(PlaceSearch.ParseXiaomi(XiaomiYuhang)[0], null, true) is { Unsure: false, Levels: ["余杭区", "杭州市", "浙江省"] });
        check("Located in the mainland when Xiaomi does not answer: BigDataCloud's names alone, with their endings",
            PlaceSearch.MainlandNames(wuchang, true).SequenceEqual(["五常街道", "余杭区", "杭州市", "浙江省"]) && PlaceSearch.MainlandNames(wuchang, false).SequenceEqual(["杭州市", "浙江省"]));
        var other = PlaceSearch.ParseBigDataCloud(BigDataCloudWuchang.Replace("餘杭區", "西湖區"))!;
        check("Located in the mainland: no street from a county the other service does not name", PlaceSearch.MainlandNames(xiaomi, other, true).Levels[0] == "余杭");
        check("China Weather by the network address: a place in the mainland only", PlaceSearch.ParseIp("""var ip="x";var id="101281601";var addr="广东,东莞,东莞";""") == ("101281601", "广东", "东莞", "东莞")
            && PlaceSearch.ParseIp("""var ip="x";var id="";var addr="";""") is null);
        check("The city of the network address among Xiaomi's places", PlaceSearch.CityOf("101210106", "杭州", PlaceSearch.ParseXiaomi(XiaomiHangzhou))?.Name == "杭州市"
            && PlaceSearch.CityOf("101281601", "东莞", PlaceSearch.ParseXiaomi(XiaomiDongguan))?.Name == "东莞市");
    }
}
