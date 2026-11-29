namespace HouseChat.Ui;

/// <summary>Claims in the HouseChat sign-in cookie, shared by the host (which issues them) and the UI (which shows them).</summary>
public static class HcClaims
{
    public const string UserId = "hc:uid";
    public const string Handle = "hc:handle";
    public const string Moderator = "hc:mod";
    public const string ModeratorPolicy = "Moderator";
}
