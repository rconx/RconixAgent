using RconixAgent.Services;

namespace RconixAgent.Tests;

internal sealed class FakeRconPassword(string password = "") : IRconPassword
{
    public string Password { get; private set; } = password;

    public int Writes { get; private set; }

    public string Read() => Password;

    public void Write(string password)
    {
        Password = password;
        Writes++;
    }
}
