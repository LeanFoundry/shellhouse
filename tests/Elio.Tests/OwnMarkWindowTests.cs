using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.VisualTree;
using Elio.Core;
using Elio.UI;
using Path = Avalonia.Controls.Shapes.Path;

namespace Elio.Tests;

/// <summary>What the window shows of this app, and not of the Elio it was made from.</summary>
[Collection(WindowCollection.Name)]
public sealed class OwnMarkWindowTests(WindowFixture app)
{
    [Fact]
    public void TheMark_IsTheIcon_WhereverTheWindowShowsIt() => app.Run(window =>
    {
        XElement icon = XElement.Load(System.IO.Path.Combine(LanguageCheck.RepositoryRoot(), "docs", "icon.svg"));
        string[] expected = icon.Elements().Where(e => e.Name.LocalName == "path")
            .Select(e => Described(Geometry.Parse((string)e.Attribute("d")!), Color.Parse((string)e.Attribute("stroke")!))).ToArray();
        Color tile = Color.Parse((string)icon.Elements().First().Attribute("fill")!);

        List<Control> marks = window.View.GetVisualDescendants().OfType<Control>().Where(c => Equals(c.Tag, "mark")).ToList();
        Assert.Equal(3, marks.Count);
        foreach (Control mark in marks)
        {
            Canvas drawing = Assert.IsType<Canvas>(Assert.IsType<Viewbox>(mark).Child);
            Assert.Equal(tile, Assert.IsAssignableFrom<ISolidColorBrush>(drawing.Children.OfType<Rectangle>().Single().Fill).Color);
            Assert.Equal(expected, drawing.Children.OfType<Path>().Select(p => Described(p.Data!, ((ISolidColorBrush)p.Stroke!).Color)));
        }
    });

    [Fact]
    public void TheLocalShellOnTheStartPage_HasTheColorsOfTheIcon() => app.Run(window =>
    {
        Border choice = window.Find<Border>("welcome-local-shell");
        Border tile = ((StackPanel)choice.Child!).Children.OfType<Border>().Single();
        Rectangle mark = window.View.GetVisualDescendants().OfType<Control>().First(c => Equals(c.Tag, "mark")).GetVisualDescendants().OfType<Rectangle>().Single();

        Assert.Equal(((ISolidColorBrush)mark.Fill!).Color, Assert.IsAssignableFrom<ISolidColorBrush>(tile.Background).Color);
    });

    private static string Described(Geometry shape, Color color) => $"{shape.Bounds} {color}";

    [Theory]
    [InlineData("elio-share://sync.elio.sh/k7qm2xpd9rk7qm2xpd9r")]
    [InlineData("elio-share://elio.sh:4100")]
    [InlineData("shellhouse-share://elio.sh:4100")]
    public void ATerminalSharedThroughTheServersOfElio_IsNotOpened(string link) => app.Run(window =>
    {
        window.Run(L.T("Watch a shared terminal"));
        window.Find<TextBox>("text", window.Dialogs).Text = link;
        window.Click(window.Find<Button>("primary", window.Dialogs));

        window.Until(() => WindowDriver.Texts(window.Dialogs).Contains("Terminals shared through Elio's servers are not opened."), "the link to be turned down");
        window.Click(window.Find<Button>("primary", window.Dialogs));
    });
}
