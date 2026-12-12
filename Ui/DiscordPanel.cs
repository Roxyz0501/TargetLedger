using System.Security.Cryptography;
using System.Text;
using Dalamud.Bindings.ImGui;

namespace TargetLedger;

internal sealed partial class LedgerWindow
{
    private readonly IDiscordControl discord;
    private readonly byte[] urlDraft = new byte[1024];
    private static readonly string[] StatusKeys = Enum.GetNames<DiscordStatus>().Select(s => "Discord" + s).ToArray();

    // The field is write-only. An existing webhook never goes into the UI buffer.
    private void DiscardUrl() => CryptographicOperations.ZeroMemory(urlDraft);

    private void DrawDiscord()
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextColored(Teal, "Discord");
        ImGui.TextWrapped(T("DiscordScope"));
        ImGui.PushStyleColor(ImGuiCol.Text, Amber);
        ImGui.TextWrapped(T("ShotsDiscord"));
        ImGui.PopStyleColor();
        ImGui.Spacing();

        var configured = discord.Configured;
        var status = discord.Status;
        var hasUrl = configured || status == DiscordStatus.Locked;
        ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X, 22 * ImGui.GetFontSize()));
        ImGui.InputTextWithHint("###DiscordUrl", T("DiscordUrl"), urlDraft.AsSpan(),
            ImGuiInputTextFlags.Password | ImGuiInputTextFlags.NoUndoRedo | ImGuiInputTextFlags.AutoSelectAll);
        var hasDraft = urlDraft[0] != 0;
        if (ImGui.GetContentRegionAvail().X > 46 * ImGui.GetFontSize()) ImGui.SameLine();
        ImGui.BeginDisabled(!hasDraft);
        bool apply = ImGui.Button(Control(hasUrl ? "DiscordReplace" : "DiscordApply"));
        ImGui.EndDisabled();
        if (apply)
        {
            try
            {
                int end = Array.IndexOf(urlDraft, (byte)0);
                if (end > 0) discord.SetUrl(Encoding.UTF8.GetString(urlDraft, 0, end).Trim());
            }
            finally { DiscardUrl(); }
        }
        ImGui.SameLine();
        ImGui.BeginDisabled(!hasUrl);
        bool clear = ImGui.Button(Control("DiscordClear"));
        ImGui.EndDisabled();
        if (clear) { DiscardUrl(); discord.Clear(); }

        ImGui.Spacing();
        var enabled = discord.Enabled;
        ImGui.BeginDisabled(!enabled && (!configured || hasDraft || status == DiscordStatus.Locked));
        bool toggle = ImGui.Checkbox(Control("DiscordEnable"), ref enabled);
        ImGui.EndDisabled();
        if (toggle) discord.Enabled = enabled;

        bool canTest = configured && !hasDraft && status is DiscordStatus.Off or DiscordStatus.Ready
            or DiscordStatus.Sent or DiscordStatus.TestSent or DiscordStatus.Failed;
        ImGui.BeginDisabled(!canTest);
        bool test = ImGui.Button(Control("DiscordTest"));
        ImGui.EndDisabled();
        if (test) discord.Test();
        if (status == DiscordStatus.Paused)
        {
            ImGui.SameLine();
            ImGui.BeginDisabled(!configured || hasDraft);
            bool resume = ImGui.Button(Control("DiscordResume"));
            ImGui.EndDisabled();
            if (resume) discord.Resume();
        }

        ImGui.Spacing();
        var tint = status switch
        {
            DiscordStatus.Ready or DiscordStatus.Sent or DiscordStatus.TestSent => Teal,
            DiscordStatus.Off or DiscordStatus.Sending => Muted,
            _ => Amber,
        };
        ImGui.PushStyleColor(ImGuiCol.Text, tint);
        ImGui.TextWrapped(T(StatusKeys[(int)status]));
        ImGui.PopStyleColor();
    }
}
