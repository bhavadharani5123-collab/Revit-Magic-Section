using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;

namespace MagicSection;

/// <summary>
///     Revit external application entry point that initializes the Magic Section ribbon panel and button.
/// </summary>
public sealed class Application : IExternalApplication
{
    private const string TabName = "Magic Section";
    private const string PanelName = "Commands";

    public Result OnStartup(UIControlledApplication application)
    {
        try
        {
            CreateRibbon(application);
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            TaskDialog.Show("Magic Section Startup Error", "Failed to initialize Magic Section ribbon:\n" + ex.Message);
            return Result.Failed;
        }
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        return Result.Succeeded;
    }

    private void CreateRibbon(UIControlledApplication application)
    {
        // 1. Create or get Ribbon Tab
        try
        {
            application.CreateRibbonTab(TabName);
        }
        catch
        {
            // Tab already exists
        }

        // 2. Create or get Ribbon Panel
        RibbonPanel? panel = null;
        try
        {
            var panels = application.GetRibbonPanels(TabName);
            panel = panels?.FirstOrDefault(p => string.Equals(p.Name, PanelName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            // Panel search error handled below
        }

        if (panel == null)
        {
            try
            {
                panel = application.CreateRibbonPanel(TabName, PanelName);
            }
            catch
            {
                panel = application.CreateRibbonPanel(PanelName);
            }
        }

        // 3. Register PushButton
        string assemblyPath = Assembly.GetExecutingAssembly().Location;
        var buttonData = new PushButtonData(
            "MagicSectionCommand",
            "Magic\nSection",
            assemblyPath,
            typeof(MagicSectionCommand).FullName)
        {
            ToolTip = "Create native section views framing selected model elements with custom margins and depth.",
            LargeImage = LoadPngResource("RibbonIcon32.png"),
            Image = LoadPngResource("RibbonIcon16.png")
        };

        panel.AddItem(buttonData);
    }

    private static BitmapImage? LoadPngResource(string iconFileName)
    {
        try
        {
            var uri = new Uri($"pack://application:,,,/MagicSection;component/Resources/Icons/{iconFileName}", UriKind.Absolute);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = uri;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            return bitmap;
        }
        catch
        {
            // Fallback: try loading from local Resources\Icons\ directory next to the assembly DLL
            try
            {
                string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? string.Empty;
                string localPath = Path.Combine(dir, "Resources", "Icons", iconFileName);
                if (File.Exists(localPath))
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(localPath, UriKind.Absolute);
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    return bitmap;
                }
            }
            catch
            {
                // Return null if fallback also fails
            }
        }
        return null;
    }
}
