using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace TargetLedger;

internal sealed partial class LedgerWindow
{
    private readonly IScreenshots screenshots;
    private LedgerRow? preview;
    private bool focusPreview, folderError;

    private void DrawShotSettings()
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Teal, T("ShotsTitle"));
        ImGui.SameLine();
        if (ImGui.Button(Control("ShotsFolder")))
        {
            folderError = true;
            try
            {
                string path = screenshots.DirectoryPath;
                if (Path.IsPathFullyQualified(path) && Directory.Exists(path))
                {
                    using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                    folderError = false;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
                or InvalidOperationException or NotSupportedException or ArgumentException) { }
        }
        if (folderError) ImGui.TextWrapped(T("ShotsFolderMissing"));
        bool enabled = config.ScreenshotsEnabled;
        if (ImGui.Checkbox(Control("ShotsEnabled"), ref enabled)) config.ScreenshotsEnabled = enabled;
        ImGui.TextWrapped(T("ShotsPrivacy"));
        if (screenshots.Failed)
        {
            ImGui.TextWrapped(T("ShotsPaused"));
            if (ImGui.Button(Control("ShotsRetry"))) screenshots.Retry();
        }
    }

    private void DrawShotButton(LedgerRow row, int index)
    {
        if (row.ScreenshotId is not { } id)
        {
            // A uniform third line keeps the table clipper accurate with mixed font sizes.
            ImGui.Dummy(new Vector2(1, ImGui.GetTextLineHeight()));
            return;
        }
        // If a new observation moves rows between mouse-down and release, keep
        // that click from opening the image of a different player.
        ImGui.PushID((nint)HashCode.Combine(index, id, row.Player));
        bool clicked = ImGui.SmallButton(Control("ShotsView"));
        ImGui.PopID();
        if (!clicked) return;
        focusPreview = true;
        if (preview?.ScreenshotId == id && preview.Started == row.Started)
        {
            // Several players can share the same captured frame. Keep the image,
            // but always show the player and time of the row that was clicked.
            preview = row;
            return;
        }
        ClosePreview();
        preview = row;
        screenshots.Open(row.Started, id);
    }

    private void CloseWindow()
    {
        DiscardUrl();
        ClosePreview();
    }

    private void ClosePreview()
    {
        if (preview == null) return;
        preview = null;
        screenshots.Close();
    }

    private void DrawPreview()
    {
        if (preview is not { ScreenshotId: { } id } row) return;
        var viewport = ImGui.GetMainViewport();
        float unit = ImGui.GetFontSize();
        ImGui.SetNextWindowSizeConstraints(new Vector2(26 * unit, 12 * unit), new Vector2(float.MaxValue));
        ImGui.SetNextWindowSize(Vector2.Min(viewport.WorkSize * .85f, new Vector2(52 * unit, 33 * unit)), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowPos(viewport.WorkPos + viewport.WorkSize * .5f, ImGuiCond.FirstUseEver, new Vector2(.5f));
        if (focusPreview)
        {
            ImGui.SetNextWindowFocus();
            focusPreview = false;
        }

        bool visible = true;
        bool expanded = ImGui.Begin(Control("TargetLedgerScreenshot"), ref visible, ImGuiWindowFlags.NoScrollbar);
        try
        {
            if (!visible || !expanded) return;
            if (ImGui.Button(Control("ShotsClose")))
            {
                visible = false;
                return;
            }
            ImGui.SameLine();
            ImGui.PushFont(gameFont);
            try { Line(row.Player, Teal); }
            finally { ImGui.PopFont(); }
            if (ImGui.GetContentRegionAvail().X > 37 * unit) ImGui.SameLine();
            Line(row.Start, Muted, row.StartZone);
            ImGui.Separator();
            if (screenshots.Loading)
            {
                ImGui.TextDisabled(T("Loading"));
                return;
            }
            if (screenshots.Image is not { Width: > 0, Height: > 0 } image)
            {
                ImGui.TextWrapped(T("ShotsMissing"));
                if (ImGui.Button(Control("Retry"))) screenshots.Open(row.Started, id);
                return;
            }

            var room = ImGui.GetContentRegionAvail();
            if (room.X < 1 || room.Y < 1) return;
            float scale = Math.Min(room.X / image.Width, room.Y / image.Height);
            var size = new Vector2(image.Width, image.Height) * scale;
            ImGui.SetCursorPos(ImGui.GetCursorPos() + (room - size) * .5f);
            ImGui.Image(image.Handle, size);
        }
        finally
        {
            ImGui.End();
            if (!visible) ClosePreview();
        }
    }
}
