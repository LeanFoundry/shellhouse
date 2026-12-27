using Avalonia.Controls;
using Elio.Core;

namespace Elio.UI;

/// <summary>What the user decided about a Localtonet device: the name to show it under.</summary>
/// <param name="Name">Empty means the name Localtonet gives the device.</param>
public sealed record DeviceEdit(string Name);

public sealed partial class DialogHost
{
    /// <summary>
    /// Edits what is kept about a Localtonet device on this computer. The device is not changed at Localtonet:
    /// its name there is what connecting asks for, so the name given here is only what Elio shows.
    /// </summary>
    /// <returns>What was decided, or null if cancelled.</returns>
    public Task<DeviceEdit?> EditDeviceAsync(HostEntry device) => Enqueue<DeviceEdit?>(null, result =>
    {
        TextBox name = Input(device.Name, tag: "name");
        name.PlaceholderText = device.Address;
        FocusWhenShown(name);

        Button save = MakeButton(L.T("Save"), primary: true);
        Button cancel = MakeButton(L.T("Cancel"), primary: false);
        void Submit()
        {
            result.TrySetResult(new DeviceEdit((name.Text ?? string.Empty).Trim()));
        }

        save.Click += (_, _) => Submit();
        cancel.Click += (_, _) => result.TrySetResult(null);
        SubmitOnEnter(name, Submit);

        return Frame(
            L.T("Edit {0}", device.Address),
            new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    Field(L.T("Name"), name),
                    Paragraph(L.T("This name is only kept on this computer. Localtonet still calls the device {0}.", device.Address)),
                },
            },
            cancel,
            save);
    });
}
