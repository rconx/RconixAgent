namespace RconixAgent.Services;

/// <summary>
/// The rcon_password convar of the server; read and written on the main game thread.
/// </summary>
public interface IRconPassword
{
    string Read();
    void Write(string password);
}
