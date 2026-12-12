namespace TargetLedger;

internal enum DiscordStatus { Off, Ready, Sending, Sent, TestSent, Invalid, Locked, RateLimited, Failed, Paused, Full }

internal interface IDiscordControl
{
    bool Configured { get; }
    bool Enabled { get; set; }
    DiscordStatus Status { get; }
    bool SetUrl(string url);
    void Clear();
    void Test();
    void Resume();
}
