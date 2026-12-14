using System.Collections.Generic;
using SZDQ.Config;

namespace SZDQ.UI
{
    /// <summary>
    /// HUD 显示项开关：**由 UI 配置里的 elements[] 推导**，不另造一套开关字段。
    ///
    /// 真实 schema（主目录 game/Assets/Config/UI/hud.ride.json）用元素 id 表达
    /// 「HUD 上有哪几件东西」：GaugeSpeed / BatteryArc / TimeChip / EventBanner / Minimap …
    /// 本轮只接**快照里有对应数据**的两件：
    ///   GaugeSpeed → 速度（<see cref="ShowSpeed"/>）
    ///   BatteryArc → 电量（<see cref="ShowBattery"/>）
    /// 其余元素（横幅 / 小地图 / 拍照入口等）还没有对应快照数据，等 UI 框架定稿再接。
    ///
    /// 没有 UI 配置时默认全开——缺配置不该让 HUD 变成空白。
    /// </summary>
    public sealed class HudOptions
    {
        public HudOptions()
        {
            ShowSpeed = true;
            ShowBattery = true;
        }

        /// <summary>是否显示速度（对应 UI 元素 GaugeSpeed）。</summary>
        public bool ShowSpeed { get; set; }

        /// <summary>是否显示电量（对应 UI 元素 BatteryArc）。</summary>
        public bool ShowBattery { get; set; }

        /// <summary>从配置目录推导开关；UI 类别缺失或没有 elements[] 时保持默认全开。</summary>
        public static HudOptions FromCatalog(ConfigCatalog catalog)
        {
            HudOptions options = new HudOptions();
            if (catalog == null) return options;

            bool sawElements = false;
            bool sawSpeed = false;
            bool sawBattery = false;
            IReadOnlyList<ConfigEntry> entries = catalog.EntriesOf(ConfigCategory.UI);
            for (int i = 0; i < entries.Count; i++)
            {
                ConfigEntry entry = entries[i];
                if (entry.Collection != "elements") continue;
                sawElements = true;
                if (entry.Id == "GaugeSpeed") sawSpeed = true;
                else if (entry.Id == "BatteryArc") sawBattery = true;
            }

            if (sawElements)
            {
                options.ShowSpeed = sawSpeed;
                options.ShowBattery = sawBattery;
            }
            return options;
        }
    }

    /// <summary>
    /// HUD 呈现接口：把快照变成屏幕上的东西。
    ///
    /// 本轮不提供默认实现是有意的：
    ///   M0 的 HUD 是 <c>M0Hud</c>（OnGUI 直绘），本轮**不改它**，
    ///   新写一个叠加层会与它重复显示同一批数字。
    /// 因此这里只立接口与路由，具体呈现方式等 UI 框架定稿后再实现。
    /// </summary>
    public interface IHudPresenter
    {
        /// <summary>呈现一份快照（按 options 决定显示哪些项）。</summary>
        void Show(HudSnapshot snapshot, HudOptions options);

        /// <summary>显示 / 隐藏整个界面。</summary>
        void SetVisible(bool visible);
    }

    /// <summary>
    /// 呈现路由：按 UI 配置（<see cref="HudOptions"/>）把快照分发给各个呈现器。
    ///
    /// 显示项开关在这里生效，呈现器只管「怎么画」，不管「该不该画」——
    /// 这样换呈现方式不用改配置语义。
    /// </summary>
    public sealed class HudPresenterRouter
    {
        private readonly List<IHudPresenter> _presenters = new List<IHudPresenter>();

        public HudPresenterRouter(HudOptions options)
        {
            Options = options ?? new HudOptions();
        }

        /// <summary>界面显示项配置（只读）。</summary>
        public HudOptions Options { get; private set; }

        /// <summary>已注册的呈现器（只读）。</summary>
        public IReadOnlyList<IHudPresenter> Presenters
        {
            get { return _presenters; }
        }

        /// <summary>注册一个呈现器。</summary>
        public void Add(IHudPresenter presenter)
        {
            if (presenter != null && !_presenters.Contains(presenter)) _presenters.Add(presenter);
        }

        /// <summary>分发一份快照（按开关裁剪）。</summary>
        public void Dispatch(HudSnapshot snapshot)
        {
            HudSnapshot filtered = Filter(snapshot, Options);
            for (int i = 0; i < _presenters.Count; i++)
            {
                _presenters[i].Show(filtered, Options);
            }
        }

        /// <summary>显示 / 隐藏全部呈现器。</summary>
        public void SetVisible(bool visible)
        {
            for (int i = 0; i < _presenters.Count; i++) _presenters[i].SetVisible(visible);
        }

        /// <summary>
        /// 按 UI 配置裁剪快照：关掉的项用中性值填掉，
        /// 这样呈现器不用各自判断「这一项要不要显示」。
        ///
        /// 注意：就地修改传入的快照（与旧实现一致，调用方不应复用同一实例）。
        /// </summary>
        public static HudSnapshot Filter(HudSnapshot snapshot, HudOptions options)
        {
            if (snapshot == null || options == null) return snapshot;
            if (!options.ShowSpeed)
            {
                snapshot.SpeedKmh = 0f;
                snapshot.MaxSpeedKmh = 0f;
            }
            if (!options.ShowBattery)
            {
                snapshot.BatteryPercent = 0f;
            }
            return snapshot;
        }
    }
}
