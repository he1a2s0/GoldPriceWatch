using GoldPriceWatch.Core;
using GoldPriceWatch.Model;
using GoldPriceWatch.ModelView;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace GoldPriceWatch
{
    /// <summary>
    /// 持仓监控窗口：买卖流水、费率、监控设置、统计与价格走势图。
    /// 关闭时隐藏到托盘，可经托盘菜单再次显示。
    /// </summary>
    public partial class HoldingWindow : Window
    {
        private readonly GoldInvestmentConfig _config;

        /// <summary>展开状态下的左栏宽度（用户调整 Splitter 时实时反映在 LeftColumn.Width 上）。</summary>
        private GridLength _expandedLeftWidth;

        /// <summary>展开状态下的右栏宽度（Star 列，由窗口尺寸 - 左栏 - Splitter - 按钮列推算而来）。</summary>
        private double _expandedRightPanelWidth;

        /// <summary>右侧面板是否处于收起状态。</summary>
        private bool _rightCollapsed;

        /// <summary>展开状态下的窗口总宽度（收起前保存，展开时直接恢复）。</summary>
        private double _expandedWindowWidth;

        /// <summary>展开状态下的 MinWidth（从 XAML 读取，收起时临时放宽以便窗口贴齐左面板宽度）。</summary>
        private double _expandedMinWidth;

        public HoldingWindow()
        {
            InitializeComponent();
            DataContext = App.Current.Services.GetRequiredService<HoldingViewModel>();
            _config = App.Current.Services.GetRequiredService<GoldInvestmentConfig>();
            Closing += HoldingWindow_Closing;

            MigrateLegacyUiState();

            // 先把持久化的左面板宽度喂给内部缓存，ApplyRightPanelCollapsed 会直接用它
            _expandedLeftWidth = new GridLength(Math.Max(460, _config.HoldingLeftPanelWidth));
            _expandedRightPanelWidth = _config.HoldingRightPanelWidth;   // 上次展开时的右面板宽度
            _expandedMinWidth = MinWidth;   // 从 XAML 取原始的展开状态最小宽度（1240）

            // 需等布局完成后才能拿到右栏实际宽度，故在 Loaded 时恢复窗口尺寸与面板状态
            Loaded += HoldingWindow_Loaded;
        }

        /// <summary>
        /// 一次性迁移：旧版 UI 状态曾存在 holding.json 中（RightPanelCollapsed/LeftPanelWidth/Window*）。
        /// 如果 goldconfig.json 里还都是默认值，且 holding.json 里有这些字段，就迁过来。
        /// HoldingStore 类已移除这些属性，之后 holding.json 保存时会自然抹掉它们。
        /// </summary>
        private void MigrateLegacyUiState()
        {
            try
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GoldPriceWatch");
                var holdingFile = Path.Combine(dir, "holding.json");
                if (!File.Exists(holdingFile)) return;

                using var doc = JsonDocument.Parse(File.ReadAllText(holdingFile));
                var root = doc.RootElement;
                bool migrated = false;

                if (!_config.HoldingRightPanelCollapsed &&
                    root.TryGetProperty("RightPanelCollapsed", out var rp) && rp.ValueKind == JsonValueKind.True)
                {
                    _config.HoldingRightPanelCollapsed = true;
                    migrated = true;
                }
                if (_config.HoldingLeftPanelWidth == 0 &&
                    root.TryGetProperty("LeftPanelWidth", out var lp) && lp.TryGetDouble(out var lpw) && lpw > 0)
                {
                    _config.HoldingLeftPanelWidth = lpw;
                    migrated = true;
                }
                if (_config.HoldingWindowWidth == 0 &&
                    root.TryGetProperty("WindowWidth", out var ww) && ww.TryGetDouble(out var wv) && wv > 0)
                {
                    _config.HoldingWindowWidth = wv;
                    migrated = true;
                }
                if (_config.HoldingWindowHeight == 0 &&
                    root.TryGetProperty("WindowHeight", out var wh) && wh.TryGetDouble(out var hv) && hv > 0)
                {
                    _config.HoldingWindowHeight = hv;
                    migrated = true;
                }
                if (_config.HoldingWindowLeft == null &&
                    root.TryGetProperty("WindowLeft", out var wl) && wl.ValueKind != JsonValueKind.Null && wl.TryGetDouble(out var lv))
                {
                    _config.HoldingWindowLeft = lv;
                    migrated = true;
                }
                if (_config.HoldingWindowTop == null &&
                    root.TryGetProperty("WindowTop", out var wt) && wt.ValueKind != JsonValueKind.Null && wt.TryGetDouble(out var tv))
                {
                    _config.HoldingWindowTop = tv;
                    migrated = true;
                }
                if (_config.HoldingWindowState == 0 &&
                    root.TryGetProperty("WindowState", out var ws) && ws.TryGetInt32(out var sv) && sv > 0)
                {
                    _config.HoldingWindowState = sv;
                    migrated = true;
                }

                if (migrated)
                {
                    // 触发 GoldInvestmentConfig setter 的 SaveToFile
                    _ = _config.HoldingRightPanelCollapsed;
                }
            }
            catch
            {
                // 迁移失败不影响启动
            }
        }

        private void HoldingWindow_Loaded(object sender, RoutedEventArgs e)
        {
            RestoreWindowState();
            ApplyRightPanelCollapsed(_config.HoldingRightPanelCollapsed, persist: false);
        }

        /// <summary>恢复上次保存的窗口尺寸、位置与窗口状态；超出主屏时按主屏范围兜底。</summary>
        private void RestoreWindowState()
        {
            var screen = SystemParameters.WorkArea;

            if (_config.HoldingWindowWidth > 0 && _config.HoldingWindowHeight > 0)
            {
                Width = Math.Max(MinWidth, Math.Min(_config.HoldingWindowWidth, SystemParameters.MaximizedPrimaryScreenWidth));
                Height = Math.Max(MinHeight, Math.Min(_config.HoldingWindowHeight, SystemParameters.MaximizedPrimaryScreenHeight));
            }

            if (_config.HoldingWindowWidth > 0 && _config.HoldingWindowHeight > 0 &&
                _config.HoldingWindowLeft.HasValue && _config.HoldingWindowTop.HasValue)
            {
                var left = _config.HoldingWindowLeft.Value;
                var top = _config.HoldingWindowTop.Value;

                if (left + Width > screen.Left && top + Height > screen.Top &&
                    left < screen.Right && top < screen.Bottom)
                {
                    Left = left;
                    Top = top;
                }
                else
                {
                    Left = screen.Left + (screen.Width - Width) / 2;
                    Top = screen.Top + (screen.Height - Height) / 2;
                }
            }

            if (_config.HoldingWindowState == (int)WindowState.Maximized)
            {
                WindowState = WindowState.Maximized;
            }
        }

        /// <summary>保存当前窗口尺寸、位置、WindowState 与展开状态下的左面板宽度到 goldconfig.json（即设即存）。</summary>
        private void SaveWindowState()
        {
            var bounds = WindowState == WindowState.Normal ?
                new Rect(Left, Top, Width, Height) : RestoreBounds;

            if (bounds.Width > 0 && bounds.Height > 0)
            {
                _config.HoldingWindowWidth = bounds.Width;
                _config.HoldingWindowHeight = bounds.Height;
                _config.HoldingWindowLeft = bounds.Left;
                _config.HoldingWindowTop = bounds.Top;
            }
            _config.HoldingWindowState = (int)WindowState;

            var leftWidth = _rightCollapsed ? _expandedLeftWidth.Value : LeftColumn.Width.Value;
            if (leftWidth > 0)
            {
                _config.HoldingLeftPanelWidth = leftWidth;
            }

            // 右面板宽度：收起时取缓存值；展开时取 ActualWidth（Star 列需要布局完成后才能测到）
            var rightWidth = _rightCollapsed ? _expandedRightPanelWidth : RightColumn.ActualWidth;
            if (rightWidth > 0)
            {
                _config.HoldingRightPanelWidth = rightWidth;
            }
        }

        /// <summary>切到指定 Tab。0=交易记录, 1=监控提醒, 2=历史记录。</summary>
        public void SelectTab(int index)
        {
            if (index >= 0 && index < LeftTabs.Items.Count)
                LeftTabs.SelectedIndex = index;
        }

        /// <summary>查看选中历史记录的详情（只读界面）。</summary>
        private void OpenHistory_Click(object sender, RoutedEventArgs e) => OpenSelectedHistory();

        /// <summary>双击历史记录行等同于点击「查看详情」。</summary>
        private void OpenHistory_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
            => OpenSelectedHistory();

        private void OpenSelectedHistory()
        {
            if (DataContext is not HoldingViewModel vm || vm.SelectedHistory is not { } record)
                return;

            new HistoryWindow(record) { Owner = this }.Show();
        }

        /// <summary>删除选中的历史记录（先二次确认）。</summary>
        private void DeleteHistory_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not HoldingViewModel vm || vm.SelectedHistory is not { } record)
                return;

            var result = MessageBox.Show(this, $"确定删除历史记录 {record.Name}？", "删除历史记录",
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result == MessageBoxResult.Yes)
            {
                vm.DeleteHistory(record);
            }
        }

        /// <summary>删除一条交易记录（先二次确认）。</summary>
        private void DeleteOrder_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not HoldingViewModel vm || sender is not FrameworkElement { DataContext: OrderRecord order })
                return;

            var result = MessageBox.Show(this,
                $"确定删除 {order.Time:MM-dd HH:mm} {order.SideText}记录（金额 {order.Amount:F2} 元）？",
                "删除交易记录", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result == MessageBoxResult.Yes)
            {
                vm.DeleteOrder(order);
            }
        }

        /// <summary>清空当前交易记录（先二次确认）。</summary>
        private void ClearOrders_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not HoldingViewModel vm || vm.Orders.Count == 0)
                return;

            var result = MessageBox.Show(this, $"确定清空全部 {vm.Orders.Count} 条交易记录？", "清空交易记录",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result == MessageBoxResult.Yes)
            {
                vm.ClearOrders();
            }
        }

        private void ToggleRight_Click(object sender, RoutedEventArgs e)
        {
            ApplyRightPanelCollapsed(!_rightCollapsed, persist: true);
        }

        /// <summary>切换右侧面板显示/隐藏；persist=true 时写回 goldconfig.json 以便下次启动记忆（即设即存）。</summary>
        private void ApplyRightPanelCollapsed(bool collapsed, bool persist)
        {
            var changed = _rightCollapsed != collapsed;

            if (changed && collapsed)
            {
                // 即将从展开→收起：先测量再收起，RightColumn 的 ActualWidth 才能取到有效值
                _expandedLeftWidth = LeftColumn.Width;
                _expandedRightPanelWidth = RightColumn.ActualWidth;
                _expandedWindowWidth = ActualWidth;
            }

            _rightCollapsed = collapsed;

            // ═══════════════════════════════════════════════════════════════
            // 彻底隔离 GridSplitter：ResizeBehavior="PreviousAndNext" 在任何布局
            // 变化时都可能插手重分配左右列宽。单靠设 SplitterColumn=0 不足以让它
            // "失明"——它作为控件仍参与 WPF 布局协调。必须用 Visibility=Collapsed
            // 把它从可视树中彻底移除，整个切换过程它都完全不存在。
            // ═══════════════════════════════════════════════════════════════
            Splitter.Visibility = Visibility.Collapsed;
            SplitterColumn.Width = new GridLength(0);

            RightPanel.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            RightColumn.Width = collapsed ? new GridLength(0) : new GridLength(1, GridUnitType.Star);

            // ★ 左面板宽度始终保持用户设定的固定值，不随右面板显隐变化
            LeftColumn.Width = _expandedLeftWidth;

            // ═══ 所有列宽已设，现在直接、同步地计算窗口宽度 ═══
            // 收起：窗口宽度 = 左面板 + ToggleColumn + Grid.Margin + 窗口边框
            // 展开：还原展开时的窗口总宽度
            if (changed && collapsed)
            {
                MinWidth = 0;   // 先解锁，解除 XAML MinWidth=1240 的锁
                var frame = SystemParameters.WindowNonClientFrameThickness;
                var contentWidth = _expandedLeftWidth.Value + ToggleColumn.Width.Value
                                  + RootGrid.Margin.Left + RootGrid.Margin.Right
                                  + frame.Left + frame.Right
                                  + 7;   // 实测补偿：DPI 缩放/按钮 Border/Margin 造成的微小偏差
                MinWidth = contentWidth;
                Width = contentWidth;
            }
            else if (changed && !collapsed)
            {
                MinWidth = _expandedMinWidth;
                Width = _expandedWindowWidth > 0
                    ? Math.Max(MinWidth, _expandedWindowWidth)
                    : Math.Max(MinWidth, Width);
            }

            ToggleRightButton.Content = collapsed ? "‹" : "›";
            ToggleRightButton.ToolTip = collapsed ? "展开右侧面板" : "收起右侧面板";

            // ═══ 窗口尺寸已设好，等布局引擎跑完一轮后恢复 GridSplitter ═══
            // Splitter 收起时保持 Collapsed，不动它
            Dispatcher.BeginInvoke(new Action(() =>
            {
                SplitterColumn.Width = collapsed ? new GridLength(0) : new GridLength(6);
                Splitter.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            }), System.Windows.Threading.DispatcherPriority.Loaded);

            if (persist)
            {
                _config.HoldingRightPanelCollapsed = collapsed;
            }
        }

        private void HoldingWindow_Closing(object? sender, CancelEventArgs e)
        {
            // 不管是隐藏到托盘还是真正退出，都先把当前窗口状态写进 goldconfig.json
            SaveWindowState();

            // 托盘菜单退出时放行；否则隐藏到托盘（关闭后无法再次显示）
            if (App.Current.IsShuttingDown)
            {
                return;
            }

            e.Cancel = true;
            Hide();
        }
    }
}
