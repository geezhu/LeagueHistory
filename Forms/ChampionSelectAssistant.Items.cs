using League.Models;
using League.Services;
using League.UIHelpers;
using Newtonsoft.Json.Linq;

namespace League;

internal sealed partial class ChampionSelectAssistant
{
    private void PositionEquipmentEditor(Form editor, Size? minimum = null)
    {
        Rectangle work = Screen.FromControl(this).WorkingArea,
            client = work;
        foreach (var process in System.Diagnostics.Process.GetProcessesByName("LeagueClientUx"))
        {
            using (process)
            {
                try
                {
                    var handle = process.MainWindowHandle;
                    if (
                        handle == IntPtr.Zero
                        || !IsWindowVisible(handle)
                        || IsIconic(handle)
                        || !GetWindowRect(handle, out var rect)
                    )
                    {
                        continue;
                    }

                    client = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
                    work = Screen.FromHandle(handle).WorkingArea;
                    break;
                }
                catch
                { /* Fall back to the current monitor if the client exits. */
                }
            }
        }
        var minimumSize = minimum ?? Dip(530, 460);
        editor.MinimumSize = new Size(
            Math.Min(minimumSize.Width, work.Width),
            Math.Min(minimumSize.Height, work.Height)
        );
        editor.Bounds = DialogPlacement.CenteredOn(client, work, editor.Size);
    }

    private static string ItemOption(JObject option) =>
        OpggRecommendations.ItemOption(option, id => FormMain.Globals.resLoading.GetItemById(id)?.Name);

    private void AddEquipmentChoices(OpggBuild build, CancellationToken token)
    {
        var cores = OpggItemSetService.Options(build.Data, "core_items");
        if (cores.Length == 0)
        {
            Line("暂无核心装备方案");
            return;
        }
        var section = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MaximumSize = new Size(ContentWidth, 0),
            Margin = Padding.Empty,
        };
        var select = new Controls.EquipmentComboBox(cores, token) { Width = Dip(190), Margin = DipPadding(0, 0, 4, 0) };
        var configure = new Button
        {
            Text = "配置出装",
            Width = Dip(82),
            Height = select.Height,
            FlatStyle = FlatStyle.Flat,
            Margin = Padding.Empty,
            BackColor = Color.FromArgb(16, 45, 57),
            ForeColor = ForeColor,
        };
        configure.FlatAppearance.BorderColor = Color.FromArgb(42, 72, 83);
        configure.FlatAppearance.MouseOverBackColor = Color.FromArgb(23, 65, 78);
        configure.FlatAppearance.MouseDownBackColor = Color.FromArgb(23, 82, 95);
        section.Controls.AddRange(new Control[] { select, configure });
        section.SetFlowBreak(configure, true);
        _body.Controls.Add(section);
        int starterIndex = 0,
            bootsIndex = 0;
        void Refresh() => _tips.SetToolTip(select, ItemOption(cores[select.SelectedIndex]));
        select.SelectedIndexChanged += (_, _) =>
        {
            if (!token.IsCancellationRequested)
            {
                Refresh();
            }
        };
        Refresh();
        configure.Click += (_, _) =>
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            ShowEquipmentEditor(
                build,
                cores,
                select.SelectedIndex,
                starterIndex,
                bootsIndex,
                token,
                (core, starter, boots) =>
                {
                    if (token.IsCancellationRequested || select.IsDisposed)
                    {
                        return;
                    }

                    starterIndex = starter;
                    bootsIndex = boots;
                    select.SelectedIndex = core;
                }
            );
        };
    }

    private void ShowEquipmentEditor(
        OpggBuild build,
        JObject[] cores,
        int coreIndex,
        int starterIndex,
        int bootsIndex,
        CancellationToken token,
        Action<int, int, int> changed,
        string source = "OP.GG"
    )
    {
        using var editor = new Controls.AssistantEquipmentEditor(
            build,
            cores,
            coreIndex,
            starterIndex,
            bootsIndex,
            token,
            changed,
            source,
            this,
            _tips,
            ItemOption,
            form => PositionEquipmentEditor(form)
        );
        editor.ShowDialog(this);
    }
}
