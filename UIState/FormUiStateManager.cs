using System.Diagnostics;
using League.Controls;
using League.Infrastructure;
using League.Services;
using League.UIHelpers;

namespace League.UIState
{
    /// <summary>
    /// 管理主窗体的UI状态，包括LCU连接状态、加载提示、Tab切换等
    /// </summary>
    public class FormUiStateManager
    {
        private readonly FormMain _form;
        private LoadingCard? _loadingOverlay;
        private Panel? _waitingPanel;
        private ToolTip _toolTip = new ToolTip();
        private int _lastIndex = -1;
        private readonly HashSet<Control> _tooltipOwners = new();

        public bool IsGame { get; set; }
        public bool LcuReady { get; set; }

        public FormUiStateManager(FormMain form)
        {
            _form = form;
            InitializeToolTip();
        }

        private void InitializeToolTip()
        {
            _toolTip.AutoPopDelay = 5000;
            _toolTip.InitialDelay = 100;
            _toolTip.ReshowDelay = 100;
            _toolTip.ShowAlways = true;
        }

        #region 加载提示

        /// <summary>
        /// 在窗口中央显示一张加载卡片；已在显示时只更新文案。
        /// </summary>
        public void ShowLoadingIndicator(string message = "正在加载，请稍候…")
        {
            SafeInvoke(
                _form,
                () =>
                {
                    if (_loadingOverlay != null && !_loadingOverlay.IsDisposed && _loadingOverlay.Message == message)
                    {
                        return;
                    }

                    CleanupCurrentLoadingOverlay();
                    _loadingOverlay = new LoadingCard(message) { Anchor = AnchorStyles.None };
                    _loadingOverlay.Location = new Point(
                        (_form.ClientSize.Width - _loadingOverlay.Width) / 2,
                        (_form.ClientSize.Height - _loadingOverlay.Height) / 2
                    );
                    _form.Controls.Add(_loadingOverlay);
                    _loadingOverlay.BringToFront();
                }
            );
        }

        /// <summary>
        /// 隐藏加载提示
        /// </summary>
        public void HideLoadingIndicator()
        {
            SafeInvoke(_form, CleanupCurrentLoadingOverlay);
        }

        private void CleanupCurrentLoadingOverlay()
        {
            if (_loadingOverlay == null)
            {
                return;
            }

            _form.Controls.Remove(_loadingOverlay);
            _loadingOverlay.Dispose();
            _loadingOverlay = null;
        }

        #endregion

        #region LCU连接状态管理

        public void SetLcuUiState(bool connected, bool inGame)
        {
            ClearAllStatusMessages(_form.panelMatchList);
            ClearAllStatusMessages(_form.penalGameMatchData);

            if (!connected)
            {
                SafeInvoke(_form.panelMatchList, () => ShowLcuNotConnectedMessage(_form.panelMatchList));
                SafeInvoke(_form.penalGameMatchData, () => ShowLcuNotConnectedMessage(_form.penalGameMatchData));
            }
            else if (!inGame)
            {
                SafeInvoke(_form.penalGameMatchData, () => ShowWaitingForGameMessage(_form.penalGameMatchData));
            }
        }

        private void ClearAllStatusMessages(Control parentControl)
        {
            SafeInvoke(
                parentControl,
                () =>
                {
                    var statusPanels = parentControl
                        .Controls.OfType<Panel>()
                        .Where(p => p != _form.tableLayoutPanel1 && p != _loadingOverlay)
                        .ToList();

                    foreach (var panel in statusPanels)
                    {
                        if (IsStatusPanel(panel))
                        {
                            parentControl.Controls.Remove(panel);
                            panel.Dispose();
                        }
                    }
                }
            );
        }

        private bool IsStatusPanel(Panel panel)
        {
            if (panel is ClientStatusCard)
            {
                return true;
            }

            var labels = panel.Controls.OfType<Label>();
            if (
                labels.Any(l =>
                    l.Text.Contains("正在检测客户端连接")
                    || l.Text.Contains("正在重新连接")
                    || l.Text.Contains("正在等待加入游戏")
                )
            )
            {
                return true;
            }

            if (panel.Controls.OfType<ProgressBar>().Any())
            {
                return true;
            }

            return false;
        }

        private void ShowLcuNotConnectedMessage(Control parentControl)
        {
            parentControl.Controls.Clear();
            var panel = new ClientStatusCard(ClientStatus.NotConnected);
            panel.Left = (parentControl.Width - panel.Width) / 2;
            panel.Top = (parentControl.Height - panel.Height) / 2;
            panel.Anchor = AnchorStyles.None;
            parentControl.Controls.Add(panel);
        }

        private void ShowWaitingForGameMessage(Control parentControl)
        {
            if (_waitingPanel != null)
            {
                if (parentControl.Controls.Contains(_waitingPanel))
                {
                    parentControl.Controls.Remove(_waitingPanel);
                }

                _waitingPanel.Dispose();
                _waitingPanel = null;
            }

            League.Controls.PlayerTeamsLayout.Hide(_form.tableLayoutPanel1);

            _waitingPanel = new ClientStatusCard(ClientStatus.WaitingForGame);
            _waitingPanel.Left = (parentControl.Width - _waitingPanel.Width) / 2;
            _waitingPanel.Top = (parentControl.Height - _waitingPanel.Height) / 2;
            _waitingPanel.Anchor = AnchorStyles.None;

            parentControl.Controls.Add(_waitingPanel);
        }

        #endregion

        #region Tab控制相关

        public void HandleImageTabControlMouseMove(object? sender, MouseEventArgs e)
        {
            var tabControl = sender as ImageTabControl;
            if (tabControl == null)
            {
                return;
            }

            for (int i = 0; i < tabControl.TabPages.Count; i++)
            {
                Rectangle r = tabControl.GetTabRect(i);
                if (r.Contains(e.Location))
                {
                    if (_lastIndex != i)
                    {
                        _lastIndex = i;
                        HideToolTipWhenDestroyed(tabControl);
                        Point clientPos = tabControl.PointToClient(Cursor.Position);
                        _toolTip.Show(
                            tabControl.TabPages[i].Text,
                            tabControl,
                            clientPos.X + 10,
                            clientPos.Y + 10,
                            1500
                        );
                    }
                    return;
                }
            }

            _toolTip.SetToolTip(tabControl, null);
            _lastIndex = -1;
        }

        // The tooltip hides itself on a timer that reads the control's handle. Hide it while the handle still exists,
        // or the timer's message reaches a disposed control and throws out of the message loop.
        private void HideToolTipWhenDestroyed(Control owner)
        {
            if (!_tooltipOwners.Add(owner))
            {
                return;
            }

            owner.HandleDestroyed += (_, _) => _toolTip.Hide(owner);
            owner.Disposed += (_, _) => _tooltipOwners.Remove(owner);
        }

        public void HandleTabSelectionChanged(int selectedIndex, Poller tab1Poller)
        {
            switch (selectedIndex)
            {
                case 0:
                    tab1Poller.Stop();
                    break;
                case 1:
                    StartTab1Polling(tab1Poller);
                    break;
                case 2:
                case 3:
                case 4:
                    tab1Poller.Stop();
                    break;
            }
        }

        private void StartTab1Polling(Poller poller)
        {
            poller.Start(
                async () =>
                {
                    try
                    {
                        SetLcuUiState(LcuReady, IsGame);
                    }
                    catch (Exception ex)
                    {
                        AppLog.Shared.Warn(LogCategory.Ui, "Tab1Poller轮询异常", ex);
                    }
                },
                3000
            );
        }

        #endregion

        #region 工具方法

        public static void SafeInvoke(Control? control, Action action)
        {
            if (control == null || control.IsDisposed || action == null)
            {
                return;
            }

            if (control.IsHandleCreated)
            {
                if (control.InvokeRequired)
                {
                    try
                    {
                        control.BeginInvoke(action);
                    }
                    catch { }
                }
                else
                {
                    try
                    {
                        action();
                    }
                    catch (Exception ex)
                    {
                        AppLog.Shared.Warn(LogCategory.Ui, "[SafeInvoke]", ex);
                    }
                }
            }
            else
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    AppLog.Shared.Warn(LogCategory.Ui, "[SafeInvoke]", ex);
                }
            }
        }

        // 同步执行 UI方法
        public static void SafeInvokeSync(Control? control, Action action)
        {
            if (control == null || control.IsDisposed || action == null)
            {
                return;
            }

            if (control.IsHandleCreated && control.InvokeRequired)
            {
                try
                {
                    control.Invoke(action);
                }
                catch (Exception ex)
                {
                    AppLog.Shared.Warn(LogCategory.Ui, "[SafeInvokeSync]", ex);
                }
            }
            else
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    AppLog.Shared.Warn(LogCategory.Ui, "[SafeInvokeSync]", ex);
                }
            }
        }

        public static void SafeInvoke(Form form, Action action)
        {
            SafeInvoke((Control)form, action);
        }

        #endregion
    }
}
