using System.Security.Cryptography;
using Agience.Core;

namespace Agience.Manager;

/// <summary>
/// The processes a supervisor reports in a process-status artifact, and the buttons that ask it to
/// start, stop or restart one.
/// </summary>
/// <remarks>
/// <para>
/// The page signs in to Agience with an API key and reads every artifact of kind
/// <c>process</c> in one collection. A button writes a request artifact; the supervisor acts on it
/// and writes its status again, so the row changes at a later read, not at the click. The page says
/// so rather than painting a state nobody has confirmed.
/// </para>
/// <para>
/// It reads every <see cref="Every"/> while visible, and not at all while hidden.
/// </para>
/// </remarks>
public sealed class ProcessesPage : PageControl
{
    /// <summary>How often a visible page reads again.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(15);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly TextBox _endpoint = new();
    private readonly TextBox _collection = new();
    private readonly TextBox _key = new();
    private readonly Button _signIn = new();
    private readonly Label _headline = new();
    private readonly ListView _rows = new();
    private readonly Button _start = new();
    private readonly Button _stop = new();
    private readonly Button _restart = new();
    private readonly Button _log = new();
    private readonly System.Windows.Forms.Timer _timer = new();

    private ProcessSettings _settings = ProcessSettings.Load();
    private IReadOnlyList<ProcessStatus> _statuses = Array.Empty<ProcessStatus>();
    private bool _busy;

    public ProcessesPage()
    {
        Field("MCP endpoint", _endpoint, 4, "https://mantle.example.com/mcp");
        Field("Collection id", _collection, 34, "the collection that holds the status artifacts");
        Field("API key", _key, 64, _settings.ProtectedKey.Length > 0 ? "saved (paste a new key to replace it)" : "");
        _key.UseSystemPasswordChar = true;
        _endpoint.Text = _settings.Endpoint;
        _collection.Text = _settings.Collection;

        _signIn.Text = "Sign in";
        _signIn.Location = new Point(694, 62);
        _signIn.Size = new Size(110, 28);
        _signIn.Click += (_, _) => SignIn();
        Controls.Add(_signIn);

        _headline.AutoSize = false;
        _headline.Location = new Point(4, 100);
        _headline.Size = new Size(820, 24);
        _headline.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(_headline);

        _rows.Location = new Point(4, 128);
        _rows.Size = new Size(820, 266);
        _rows.View = View.Details;
        _rows.FullRowSelect = true;
        _rows.MultiSelect = false;
        _rows.HideSelection = false;
        _rows.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        _rows.Columns.Add("Process", 200);
        _rows.Columns.Add("State", 90);
        _rows.Columns.Add("Since", 150);
        _rows.Columns.Add("Restarts", 70);
        _rows.Columns.Add("Last exit", 70);
        _rows.Columns.Add("Last heartbeat", 220);
        _rows.SelectedIndexChanged += (_, _) => UpdateButtons();
        _rows.DoubleClick += (_, _) => ShowLog();
        Controls.Add(_rows);

        var y = 404;
        Button(_start, "Start", 4, y, () => Ask(ProcessAction.Start));
        Button(_stop, "Stop", 122, y, () => Ask(ProcessAction.Stop));
        Button(_restart, "Restart", 240, y, () => Ask(ProcessAction.Restart));
        Button(_log, "View log", 358, y, ShowLog);

        _timer.Interval = (int)Every.TotalMilliseconds;
        _timer.Tick += (_, _) => _ = ReadAsync();
        Say(_settings.Complete ? "Reading..." : "Not signed in. Enter the endpoint, the collection and an API key.");
        UpdateButtons();
    }

    public override void OnShown()
    {
        _timer.Start();
        _ = ReadAsync();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
        {
            _timer.Stop();
        }
    }

    private void Field(string label, TextBox box, int y, string hint)
    {
        Controls.Add(new Label { Text = label, Location = new Point(4, y + 4), Size = new Size(110, 22) });
        box.Location = new Point(118, y);
        box.Size = new Size(566, 26);
        box.PlaceholderText = hint;
        Controls.Add(box);
    }

    private void Button(Button button, string text, int x, int y, Action onClick)
    {
        button.Text = text;
        button.Location = new Point(x, y);
        button.Size = new Size(110, 30);
        button.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        button.Click += (_, _) => onClick();
        Controls.Add(button);
    }

    private static byte[] Protect(byte[] data) =>
        ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);

    private static byte[] Unprotect(byte[] data) =>
        ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);

    private void SignIn()
    {
        _settings.Endpoint = _endpoint.Text.Trim();
        _settings.Collection = _collection.Text.Trim();
        if (_key.Text.Trim().Length > 0)
        {
            _settings.SetKey(_key.Text.Trim(), Protect);
            _key.Text = "";
            _key.PlaceholderText = "saved (paste a new key to replace it)";
        }

        _settings.Save();
        _ = ReadAsync();
    }

    private ProcessSource? Source()
    {
        var key = _settings.Key(Unprotect);
        return _settings.Complete && key.Length > 0
            ? new ProcessSource(new ArtifactClient(_settings.Endpoint, key, Http), _settings.Collection)
            : null;
    }

    private async Task ReadAsync()
    {
        if (_busy || Source() is not { } source)
        {
            return;
        }

        _busy = true;
        try
        {
            _statuses = await source.ReadAsync();
            Render();
        }
        catch (Exception ex) when (ex is ArtifactCallException or HttpRequestException or TaskCanceledException)
        {
            Say("Could not read: " + ex.Message);
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    private void Render()
    {
        var now = DateTimeOffset.UtcNow;
        var selected = Selected();
        _rows.BeginUpdate();
        _rows.Items.Clear();
        foreach (var status in _statuses)
        {
            foreach (var row in status.Processes)
            {
                var beat = status.Heartbeat is { } b
                    ? $"{status.Title}: {Local(b)}{(status.IsSilent(now) ? " (silent)" : "")}"
                    : $"{status.Title}: none";
                var item = new ListViewItem(new[]
                {
                    row.Name, status.StateOf(row, now), row.Started is { } s ? Local(s) : "",
                    row.Restarts.ToString(), row.LastExit?.ToString() ?? "", beat,
                })
                { Tag = (status, row) };
                _rows.Items.Add(item);
                if (selected is { } was && was.Status.Id == status.Id && was.Row.Name == row.Name)
                {
                    item.Selected = true;
                }
            }
        }

        _rows.EndUpdate();
        var count = _statuses.Sum(s => s.Processes.Count);
        Say(_statuses.Count == 0
            ? "Signed in. No process-status artifact in this collection."
            : $"Signed in. {count} process{(count == 1 ? "" : "es")} from {_statuses.Count} supervisor{(_statuses.Count == 1 ? "" : "s")}.");
    }

    private static string Local(DateTimeOffset t) => t.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

    private (ProcessStatus Status, ProcessRow Row)? Selected() =>
        _rows.SelectedItems.Count > 0 && _rows.SelectedItems[0].Tag is (ProcessStatus s, ProcessRow r)
            ? (s, r)
            : null;

    private void UpdateButtons()
    {
        var picked = Selected() is not null;
        _start.Enabled = _stop.Enabled = _restart.Enabled = picked;
        _log.Enabled = picked;
    }

    private async void Ask(ProcessAction action)
    {
        if (Selected() is not { } pick || Source() is not { } source)
        {
            return;
        }

        try
        {
            await source.RequestAsync(pick.Status, pick.Row.Name, action);
            Say($"Asked to {action.ToString().ToLowerInvariant()} {pick.Row.Name}. The row changes when the supervisor next writes its status.");
        }
        catch (Exception ex) when (ex is ArtifactCallException or HttpRequestException or TaskCanceledException)
        {
            Say("The request was not written: " + ex.Message);
        }
    }

    private void ShowLog()
    {
        if (Selected() is not { } pick)
        {
            return;
        }

        using var form = new Form
        {
            Text = pick.Status.Title + ": log",
            Size = new Size(900, 560),
            StartPosition = FormStartPosition.CenterParent,
            Icon = Icons.Application(),
        };
        form.Controls.Add(new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Dock = DockStyle.Fill,
            Font = new Font(FontFamily.GenericMonospace, 9f),
            Text = string.Join(Environment.NewLine, pick.Status.Log),
        });
        form.ShowDialog(this);
    }

    private void Say(string text)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => Say(text));
            return;
        }

        _headline.Text = text;
    }
}
