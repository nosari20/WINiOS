using System.Xml.Linq;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>The menu bar, read from MainWindow.xaml.</summary>
public class MenuTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static IEnumerable<XElement> Menus() =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "App", "MainWindow.xaml"))
            .Descendants(Xaml + "MenuBar").Single().Elements(Xaml + "MenuBarItem");

    private static XElement Menu(string title) => Menus().Single(m => (string?)m.Attribute("Title") == title);

    [Fact]
    public void Each_menu_gives_an_access_key_to_one_item_only()
    {
        foreach (var menu in Menus())
        {
            var keys = menu.Elements().Select(e => (string?)e.Attribute("AccessKey")).OfType<string>().ToList();
            var repeated = keys.GroupBy(k => k, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key);
            Assert.True(!repeated.Any(), $"{menu.Attribute("Title")} menu: {string.Join(", ", repeated)} used more than once");
        }
    }

    [Fact]
    public void The_view_menu_opens_the_code_view()
    {
        var code = Menu("View").Elements().SingleOrDefault(e => (string?)e.Attribute("Tag") == "view:code");

        Assert.NotNull(code);
        Assert.Equal("Code", (string?)code.Attribute("Text"));
    }

    [Fact]
    public void View_menu_toggles_the_device()
    {
        var item = Menu("View").Elements().SingleOrDefault(e => (string?)e.Attribute("Tag") == "toggle-device");

        Assert.NotNull(item);
        Assert.Equal("ToggleMenuFlyoutItem", item.Name.LocalName);
        Assert.Equal("Device", (string?)item.Attribute("Text"));
    }
}
