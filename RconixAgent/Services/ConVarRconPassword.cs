using CounterStrikeSharp.API.Modules.Cvars;

namespace RconixAgent.Services;

public sealed class ConVarRconPassword : IRconPassword
{
    public static readonly ConVarRconPassword Instance = new();

    private const string ConVarName = "rcon_password";

    private ConVarRconPassword()
    {
    }

    public string Read() => ConVar.Find(ConVarName)?.StringValue ?? string.Empty;

    public void Write(string password)
    {
        ConVar conVar = ConVar.Find(ConVarName)
            ?? throw new InvalidOperationException("The rcon_password convar does not exist");
        conVar.StringValue = password;
    }
}
