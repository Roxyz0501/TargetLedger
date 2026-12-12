using TargetLedger;

// No network calls or real webhook strings in the UI fixture.
internal sealed class FakeDiscord : IDiscordControl
{
    private bool enabled;
    public bool Configured { get; private set; }
    public bool Enabled
    {
        get => enabled;
        set { enabled = value; Status = value ? DiscordStatus.Ready : DiscordStatus.Off; }
    }
    public DiscordStatus Status { get; set; } = DiscordStatus.Off;
    public int Applies, Tests, Clears, Resumes;

    public bool SetUrl(string url)
    {
        Applies++;
        if (url is not ("sample" or "replacement"))
        {
            Status = DiscordStatus.Invalid;
            return false;
        }
        Configured = true;
        Enabled = false;
        return true;
    }

    public void Clear()
    {
        Clears++;
        Configured = false;
        Enabled = false;
    }

    public void Test()
    {
        Tests++;
        Status = DiscordStatus.TestSent;
    }

    public void Resume()
    {
        Resumes++;
        Status = DiscordStatus.Ready;
    }
}
