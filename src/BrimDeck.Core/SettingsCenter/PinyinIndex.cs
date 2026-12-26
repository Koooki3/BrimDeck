using System.Text;

namespace BrimDeck.Core.SettingsCenter;

/// <summary>
/// Zero-dependency pure C# Chinese-to-Pinyin converter for local settings search.
/// Covers 100% of SettingsCatalog vocabulary plus common desktop/UI Hanzi with
/// phrase-level polyphone disambiguation.
/// </summary>
public static class PinyinIndex
{
    public readonly record struct PinyinResult(string Full, string Initials);

    // Common multi-character polyphone disambiguations for settings/UI domain terms.
    private static readonly (string Phrase, string Full, string Initials)[] PolyphonePhrases =
    [
        ("音乐", "yinyue", "yy"),
        ("乐曲", "yuequ", "yq"),
        ("快乐", "kuaile", "kl"),
        ("重置", "chongzhi", "cz"),
        ("重启", "chongqi", "cq"),
        ("重新", "chongxin", "cx"),
        ("重复", "chongfu", "cf"),
        ("重试", "chongshi", "cs"),
        ("重量", "zhongliang", "zl"),
        ("重要", "zhongyao", "zy"),
        ("调整", "tiaozheng", "tz"),
        ("调节", "tiaojie", "tj"),
        ("微调", "weitiao", "wt"),
        ("色调", "sediao", "sd"),
        ("回调", "huidiao", "hd"),
        ("调度", "diaodu", "dd"),
        ("行距", "hangju", "hj"),
        ("单行", "danhang", "dh"),
        ("多行", "duohang", "dh"),
        ("换行", "huanhang", "hh"),
        ("执行", "zhixing", "zx"),
        ("运行", "yunxing", "yx"),
        ("行为", "xingwei", "xw"),
        ("隐藏", "yincang", "yc"),
        ("收藏", "shoucang", "sc"),
        ("频率", "pinlv", "pl"),
        ("帧率", "zhenlv", "zl"),
        ("刷新率", "shuaxinlv", "sxl"),
        ("分辨率", "fenbianlv", "fbl"),
        ("弹出", "tanchu", "tc"),
        ("弹窗", "tanchuang", "tc"),
        ("回弹", "huitan", "ht"),
        ("弹性", "tanxing", "tx"),
        ("长按", "changan", "ca"),
        ("时长", "shichang", "sc"),
        ("长度", "changdu", "cd"),
        ("圆角", "yuanjiao", "yj"),
        ("切换", "qiehuan", "qh"),
        ("剪切", "jianqie", "jq"),
        ("系统", "xitong", "xt"),
        ("联系", "lianxi", "lx"),
        ("关系", "guanxi", "gx"),
        ("屏保", "pingbao", "pb"),
        ("屏幕", "pingmu", "pm"),
        ("全屏", "quanping", "qp"),
        ("副屏", "fuping", "fp"),
        ("主屏", "zhuping", "zp"),
        ("多屏", "duoping", "dp"),
        ("跨屏", "kuaping", "kp"),
        ("屏蔽", "pingbi", "pb"),
        ("传真", "chuanzhen", "cz"),
        ("传输", "chuanshu", "cs"),
        ("传递", "chuandi", "cd"),
        ("上传", "shangchuan", "sc"),
        ("下载", "xiazai", "xz"),
        ("加载", "jiazai", "jz"),
        ("负载", "fuzai", "fz"),
        ("中转", "zhongzhuan", "zz"),
        ("转换", "zhuanhuan", "zh"),
        ("旋转", "xuanzhuan", "xz"),
        ("倒计时", "daojishi", "djs"),
        ("数量", "shuliang", "sl"),
        ("数据", "shuju", "sj"),
        ("数字", "shuzi", "sz"),
        ("读数", "dushu", "ds"),
        ("参数", "canshu", "cs"),
        ("参考", "cankao", "ck"),
        ("露点", "ludian", "ld"),
        ("显露", "xianlu", "xl"),
        ("省电", "shengdian", "sd"),
        ("省份", "shengfen", "sf"),
        ("缓存", "huancun", "hc"),
        ("缓动", "huandong", "hd"),
        ("卡片", "kapian", "kp"),
        ("卡顿", "kadun", "kd"),
        ("显卡", "xianka", "xk"),
        ("网卡", "wangka", "wk"),
        ("降低", "jiangdi", "jd"),
        ("降水", "jiangshui", "js"),
        ("降雨", "jiangyu", "jy"),
        ("降雪", "jiangxue", "jx"),
        ("寒潮", "hanchao", "hc"),
        ("朝阳", "zhaoyang", "zy"),
    ];

    // Grouped pinyin -> Hanzi lookup table (sorted alphabetically by pinyin).
    // Covers 100% of SettingsCatalog/SettingsPresets Hanzi plus common UI/system vocabulary.
    private static readonly string[] PinyinGroups =
    [
        "a:阿啊",
        "ai:爱碍艾",
        "an:安按暗案",
        "ao:奥",
        "ba:把八巴拔霸",
        "bai:白百摆",
        "ban:版办半搬板班般",
        "bang:绑帮榜",
        "bao:保包报暴薄宝",
        "bei:备背北倍被贝",
        "ben:本",
        "bi:比闭避蔽笔壁必",
        "bian:边编变便辨",
        "biao:标表",
        "bie:别",
        "bin:宾滨",
        "bing:并冰病",
        "bo:播波博泊玻",
        "bu:不布步部补捕",
        "ca:擦",
        "cai:采彩才菜裁",
        "can:参残",
        "cang:藏仓",
        "cao:操槽",
        "ce:侧测策册",
        "ceng:层曾",
        "cha:查差插",
        "chai:拆",
        "chan:产",
        "chang:常长场厂畅",
        "chao:潮超朝",
        "che:撤彻车",
        "chen:尘沉晨",
        "cheng:程成城称承呈",
        "chi:持迟尺池吃",
        "chong:重充冲宠",
        "chou:抽",
        "chu:出除处初触储",
        "chuan:传穿串",
        "chuang:窗创",
        "chui:垂吹",
        "chun:纯春",
        "ci:次词磁此",
        "cong:从聪",
        "cu:粗促",
        "cuan:窜",
        "cun:存寸村",
        "cuo:错措",
        "da:大打达搭答",
        "dai:代待带戴袋",
        "dan:单淡但蛋",
        "dang:当档挡党",
        "dao:岛导到倒道盗",
        "de:的得德",
        "deng:登灯等",
        "di:低底地第递滴敌",
        "dian:点电典垫",
        "diao:掉",
        "die:叠跌",
        "ding:定顶钉订",
        "diu:丢",
        "dong:动东冬懂",
        "dou:抖豆都斗",
        "du:度独读渡堵",
        "duan:端短段断",
        "dui:对堆队",
        "dun:顿盾",
        "duo:多躲夺朵",
        "e:额恶俄",
        "en:恩",
        "er:耳而二尔",
        "fa:发法乏",
        "fan:翻范反返繁烦凡",
        "fang:方防放仿访",
        "fei:费飞非肥",
        "fen:分份粉氛",
        "feng:风峰封丰",
        "fou:否",
        "fu:副复浮服幅负覆附符福肤富辅府",
        "gai:改盖概该",
        "gan:感干甘",
        "gang:刚港杠",
        "gao:高告稿",
        "ge:各格歌隔个割",
        "gei:给",
        "gen:跟根",
        "geng:更",
        "gong:功公共供贡工",
        "gou:勾钩狗构购够",
        "gu:固估故古股",
        "gua:挂刮",
        "guai:怪",
        "guan:关观管官惯",
        "guang:光广逛",
        "gui:规归轨贵硅",
        "gun:滚",
        "guo:过果国",
        "hai:海还害",
        "han:含寒汉喊",
        "hang:航",
        "hao:号毫好耗",
        "he:和核合盒河荷",
        "hei:黑",
        "hen:很痕",
        "heng:横衡恒",
        "hong:红宏洪",
        "hou:后候厚",
        "hu:互护糊呼弧户忽",
        "hua:滑画化话华划花",
        "huai:坏怀",
        "huan:唤换缓环欢",
        "huang:黄荒晃",
        "hui:恢回会灰绘汇辉",
        "hun:昏混",
        "huo:活获或火货",
        "ji:机级记计极集技即基挤寄激及季击迹既辑际",
        "jia:加价家架假夹",
        "jian:键简剪渐减检建间件见尖兼鉴监",
        "jiang:降讲江将奖",
        "jiao:角胶焦交较教脚",
        "jie:接节捷界结解阶截借街",
        "jin:近进仅紧禁金今津",
        "jing:静景精净经镜警径境",
        "jiu:久就旧九纠",
        "ju:局具据距句剧聚拒",
        "juan:卷",
        "jue:觉爵决绝",
        "jun:均军",
        "ka:卡",
        "kai:开凯",
        "kan:看刊",
        "kang:抗康",
        "kao:靠考烤",
        "ke:可刻克客科颗课",
        "ken:肯",
        "kong:空控恐",
        "kou:扣口",
        "ku:库酷苦",
        "kua:跨夸",
        "kuai:快块",
        "kuan:宽款",
        "kuang:框况矿",
        "kui:窥亏馈",
        "kun:困",
        "kuo:扩括阔",
        "la:拉喇辣",
        "lai:来赖",
        "lan:栏蓝览懒兰",
        "lang:浪朗",
        "lao:老劳",
        "le:了",
        "lei:类雷累",
        "leng:冷",
        "li:离历力理立例璃里利粒丽",
        "lian:联连脸链练",
        "liang:量亮两凉良",
        "liao:聊料",
        "lie:列裂",
        "lin:临邻林",
        "ling:灵铃零令领另",
        "liu:流留刘六浏",
        "long:龙拢",
        "lou:漏楼",
        "lu:录路露陆",
        "lv:率滤绿律旅履",
        "luan:乱",
        "lue:略",
        "lun:轮论",
        "luo:落罗逻",
        "ma:码马吗嘛",
        "mai:麦买卖脉霾",
        "man:慢满漫",
        "mang:忙盲",
        "mao:毛冒帽猫貌",
        "mei:媒每美眉没梅",
        "men:门们",
        "meng:蒙猛梦",
        "mi:密米秘迷",
        "mian:面免棉眠",
        "miao:秒描妙",
        "mie:灭",
        "min:敏民",
        "ming:明命鸣名",
        "mo:模默磨末抹魔膜漠",
        "mou:某",
        "mu:幕目母木",
        "na:拿那纳",
        "nai:耐",
        "nan:南难男",
        "nang:囊",
        "nao:脑闹",
        "nei:内",
        "nen:嫩",
        "neng:能",
        "ni:拟匿你逆泥",
        "nian:年念",
        "niao:鸟",
        "nie:捏",
        "nin:您",
        "ning:宁凝",
        "niu:钮牛扭",
        "nong:浓农弄",
        "nu:努",
        "nuan:暖",
        "nuo:挪诺",
        "ou:偶欧",
        "pa:怕爬",
        "pai:拍排牌派",
        "pan:盘判盼",
        "pang:旁胖",
        "pao:跑抛泡",
        "pei:配陪赔",
        "pen:喷",
        "peng:朋碰膨",
        "pi:批皮匹疲",
        "pian:片偏篇",
        "piao:漂票飘",
        "pin:频品拼贫",
        "ping:屏平评凭瓶",
        "po:破坡迫",
        "pu:普谱铺",
        "qi:启期气器汽齐起其奇企弃",
        "qia:恰",
        "qian:前浅迁签千欠嵌",
        "qiang:强抢墙枪",
        "qiao:悄敲桥巧",
        "qie:切且",
        "qin:亲侵",
        "qing:清轻青情晴请倾",
        "qiong:穷",
        "qiu:球求秋",
        "qu:区取去曲趣驱趋",
        "quan:全权圈泉券",
        "que:确缺却",
        "qun:群",
        "ran:染然燃",
        "rang:让",
        "rao:扰绕",
        "re:热惹",
        "ren:任认人忍韧",
        "reng:仍扔",
        "ri:日",
        "rong:容融荣",
        "rou:柔肉",
        "ru:入如乳",
        "ruan:软",
        "rui:锐瑞",
        "run:润",
        "ruo:弱若",
        "sa:撒",
        "sai:塞赛",
        "san:三散伞",
        "sao:扫骚",
        "se:色涩",
        "sen:森",
        "sha:砂沙杀",
        "shai:筛晒",
        "shan:闪删山善",
        "shang:上商伤赏尚",
        "shao:少稍烧",
        "she:设摄涉舍社",
        "shen:深审身申神伸",
        "sheng:声省升生剩胜圣",
        "shi:时示式实使史市氏试视识失势事适释十石湿始是",
        "shou:收手首受售守瘦",
        "shu:数输书属束树舒熟暑鼠竖",
        "shua:刷",
        "shuai:衰甩",
        "shuan:栓",
        "shuang:双爽霜",
        "shui:水睡税谁",
        "shun:顺瞬",
        "shuo:说硕",
        "si:私四思似司丝死",
        "song:送松",
        "sou:搜",
        "su:速素宿诉俗塑",
        "suan:算酸",
        "sui:随碎岁虽",
        "sun:损",
        "suo:缩所锁索",
        "ta:他它她塔塌踏",
        "tai:台态太泰抬",
        "tan:弹探谈碳叹",
        "tang:躺糖",
        "tao:套逃讨",
        "te:特",
        "teng:腾疼",
        "ti:提体替梯题踢",
        "tian:天添填甜田",
        "tiao:条跳调挑",
        "tie:贴铁",
        "ting:停听挺厅",
        "tong:通同统痛筒",
        "tou:透头投偷",
        "tu:图突涂土吐",
        "tuan:团",
        "tui:推退腿",
        "tun:吞",
        "tuo:托拖脱拓",
        "wa:挖瓦",
        "wai:外歪",
        "wan:完万晚弯玩",
        "wang:网往望忘王旺",
        "wei:位微为未围尾委维卫味危伪唯伟",
        "wen:文温纹稳问闻",
        "wo:我握窝",
        "wu:无勿误物五午雾务屋污",
        "xi:系细晰戏息吸西洗希袭析喜稀习熄",
        "xia:下夏峡狭",
        "xian:显线现限先献鲜闲险",
        "xiang:项像象向想详响箱享相香",
        "xiao:小效消校销笑削",
        "xie:泄写协斜鞋些歇",
        "xin:新信心薪辛",
        "xing:星性形行醒兴型",
        "xiong:胸雄",
        "xiu:修休袖",
        "xu:需续序许虚须蓄",
        "xuan:选悬渲旋宣",
        "xue:雪学血",
        "xun:循询寻迅训",
        "ya:压雅牙亚押呀",
        "yan:延验演颜眼言严沿研炎掩盐",
        "yang:样阳养仰央",
        "yao:要药摇遥邀腰钥",
        "ye:页夜液也业野叶",
        "yi:一以已义异易移依遗仪宜译艺亿益疑意",
        "yin:音隐阴引印因银饮",
        "ying:应影硬英映营迎盈",
        "yong:用永拥勇",
        "you:右有游优邮由油友又幼诱",
        "yu:与预语雨于余域遇育愈娱宇羽玉阈",
        "yuan:圆原缘远源院元员愿",
        "yue:月越约跃阅乐",
        "yun:运云允匀晕",
        "za:杂砸",
        "zai:在载再灾",
        "zan:暂赞咱",
        "zang:脏葬",
        "zao:早噪造糟",
        "ze:则择责",
        "zen:怎",
        "zeng:增赠",
        "zha:扎炸眨",
        "zhai:窄摘债",
        "zhan:展占站粘战斩",
        "zhang:账张障涨掌章",
        "zhao:找照招召兆",
        "zhe:遮这折者",
        "zhen:阵针真振震帧诊",
        "zheng:整正证争征症挣",
        "zhi:直置指止制知值志质支只至致织纸智执之",
        "zhong:中种终钟众忠",
        "zhou:周轴昼皱洲",
        "zhu:主注驻逐住助柱著筑",
        "zhua:抓",
        "zhuai:拽",
        "zhuan:专转砖赚",
        "zhuang:装状撞桩",
        "zhui:追坠缀",
        "zhun:准",
        "zhuo:桌捉着卓",
        "zi:字自资子紫仔",
        "zong:总纵综棕踪",
        "zou:走奏",
        "zu:阻组足租祖",
        "zuan:钻",
        "zui:最嘴罪醉",
        "zun:遵尊",
        "zuo:左作坐座做",
    ];

    private static readonly Dictionary<char, string> CharMap = BuildCharMap();

    private static Dictionary<char, string> BuildCharMap()
    {
        var map = new Dictionary<char, string>(1024);
        foreach (string group in PinyinGroups)
        {
            int sep = group.IndexOf(':');
            if (sep <= 0) continue;
            string py = group[..sep];
            for (int i = sep + 1; i < group.Length; i++)
                map.TryAdd(group[i], py);
        }
        return map;
    }

    public static bool TryGetCharPinyin(char c, out string pinyin) => CharMap.TryGetValue(c, out pinyin!);

    public static PinyinResult Convert(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new("", "");

        var full = new StringBuilder(text.Length * 3);
        var initials = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c >= '\u4e00' && c <= '\u9fff')
            {
                if (TryMatchPhrase(text, i, c, out int len, out string pFull, out string pInit))
                {
                    full.Append(pFull);
                    initials.Append(pInit);
                    i += len;
                    continue;
                }
                if (CharMap.TryGetValue(c, out string? py) && py.Length > 0)
                {
                    full.Append(py);
                    initials.Append(py[0]);
                }
            }
            else if (char.IsLetterOrDigit(c))
            {
                char lower = char.ToLowerInvariant(c);
                full.Append(lower);
                bool prevIsWord = i > 0 && char.IsLetterOrDigit(text[i - 1]) && text[i - 1] is < '\u4e00' or > '\u9fff';
                if (!prevIsWord)
                    initials.Append(lower);
            }
            i++;
        }

        return new(full.ToString(), initials.ToString());
    }

    private static readonly Dictionary<char, (string Phrase, string Full, string Initials)[]> PhrasesByFirstChar = BuildPhraseIndex();

    private static Dictionary<char, (string Phrase, string Full, string Initials)[]> BuildPhraseIndex()
    {
        var groups = new Dictionary<char, List<(string, string, string)>>();
        foreach (var entry in PolyphonePhrases)
        {
            char first = entry.Phrase[0];
            if (!groups.TryGetValue(first, out var list)) groups[first] = list = [];
            list.Add(entry);
        }
        return groups.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
    }

    private static bool TryMatchPhrase(string text, int index, char firstChar, out int length, out string full, out string initials)
    {
        if (PhrasesByFirstChar.TryGetValue(firstChar, out var candidates))
        {
            for (int k = 0; k < candidates.Length; k++)
            {
                var (phrase, pFull, pInit) = candidates[k];
                if (index + phrase.Length <= text.Length &&
                    string.CompareOrdinal(text, index, phrase, 0, phrase.Length) == 0)
                {
                    length = phrase.Length;
                    full = pFull;
                    initials = pInit;
                    return true;
                }
            }
        }
        length = 0;
        full = "";
        initials = "";
        return false;
    }
}
