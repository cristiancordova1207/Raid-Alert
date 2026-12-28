namespace RaidAlert;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--test", ..]) return SelfTest.Run(args[1..]);
        if (args is ["--circuito", ..]) return SelfTest.Circuit(args[1..]);
        if (args is ["--chat", ..]) return SelfTest.ChatCircuit(args[1..]);
        if (args is ["--tarjeta"]) return new Phone(Config.Load()).Discord(Raid.None).Result ? 0 : 1; // publica la tarjeta de prueba
        using var one = new Mutex(true, "RaidAlert.Wylo", out var first);
        ApplicationConfiguration.Initialize();
        if (!first) { MessageBox.Show("Raid Alert ya está abierto (mira junto al reloj).", "Raid Alert"); return 0; }
        Application.Run(new MainForm());
        return 0;
    }
}
