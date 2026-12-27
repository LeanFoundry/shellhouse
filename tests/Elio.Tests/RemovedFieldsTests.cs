using Elio.Core;
using Elio.UI;

namespace Elio.Tests;

/// <summary>
/// Files written by a version that had more in them than this one still have to load. What is not known any more is
/// left out, and everything else is kept.
/// </summary>
public sealed class RemovedFieldsTests : TempDataDirectoryTest
{
    private void Write(string name, string json) => File.WriteAllText(Path.Combine(DataDirectory, name), json);

    [Fact]
    public void SettingsWithTheRemovedAiSettings_KeepTheRest()
    {
        Write("settings.json", """
            {
              "FontSize": 19,
              "AiPanelWidth": 420,
              "McpRunCommands": true,
              "McpTransferFiles": true,
              "AiToolsUsed": ["claude"],
              "AiToolFolder": "/somewhere",
              "McpHttpEnabled": true,
              "McpHttpPort": 5000,
              "McpHttpAllInterfaces": true,
              "McpRelayEnabled": true,
              "McpRelayServer": "https://relay.example.invalid",
              "Shortcuts": { "ai-panel": "Ctrl+Shift+A", "palette": "Ctrl+Shift+P" }
            }
            """);

        AppSettings settings = Stores.Settings().Load();

        Assert.Equal(19, settings.FontSize);
        Assert.Null(new ShortcutMap(settings.Shortcuts).KeysFor("ai-panel"));
        Assert.NotNull(new ShortcutMap(settings.Shortcuts).KeysFor("palette"));
    }

    [Fact]
    public void ServersWithTheRemovedAiSettings_KeepTheRest()
    {
        Write("hosts.json", """
            {
              "Hosts": [
                { "Name": "web", "Address": "web.example.invalid", "User": "root", "AllowMcpCommands": true, "AllowMcpFiles": true, "AllowMcpRemote": true, "ForwardAgent": true }
              ]
            }
            """);

        HostEntry host = Assert.Single(Stores.Hosts().Load().Hosts);

        Assert.Equal(("web", "web.example.invalid", "root", true), (host.Name, host.Address, host.User, host.ForwardAgent));
    }

    [Fact]
    public void SettingsWithTheRemovedLocaltonetAccounts_KeepTheRest()
    {
        Write("settings.json", """
            {
              "FontSize": 19,
              "LocaltonetAccount": "me@example.invalid",
              "LocaltonetAccounts": [ { "Id": "", "Email": "me@example.invalid" } ],
              "SyncServer": "https://sync.example.invalid/"
            }
            """);

        AppSettings settings = Stores.Settings().Load();

        Assert.Equal((19, "https://sync.example.invalid/"), (settings.FontSize, settings.SyncServer));
    }

    // Every server saved before says whether it is a Localtonet one. Devices themselves were never saved among them:
    // they were kept in a file of their own, localtonet.json, which is not read any more.
    [Fact]
    public void ServersSavedWithTheRemovedLocaltonetFields_AreStillOrdinaryServers()
    {
        Write("hosts.json", """
            {
              "Hosts": [
                { "Name": "web", "Address": "web.example.invalid", "User": "root", "Localtonet": false, "LocaltonetAccountId": null }
              ]
            }
            """);

        HostEntry host = Assert.Single(Stores.Hosts().Load().Hosts);

        Assert.Equal((HostKind.Ssh, "web", "web.example.invalid", "root"), (host.Kind, host.Name, host.Address, host.User));
    }
}
