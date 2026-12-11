using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MagicSection.Services;
using MagicSection.Settings;
using MagicSection.UI;

namespace MagicSection;

[Transaction(TransactionMode.Manual)]
public sealed class MagicSectionCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uiapp = commandData.Application;
        var uidoc = uiapp.ActiveUIDocument;
        if (uidoc?.Document is null)
        {
            TaskDialog.Show("Magic Section", "Open a Revit project before running Magic Section.");
            return Result.Cancelled;
        }

        try
        {
            var doc = uidoc.Document;
            var settingsStore = new SettingsStore();
            var settings = settingsStore.Load();

            // Collect available section view family types in this project
            var availableSectionTypes = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType))
                .Cast<ViewFamilyType>()
                .Where(v => v.ViewFamily == ViewFamily.Section)
                .Select(v => v.Name)
                .Distinct()
                .OrderBy(n => n)
                .ToList();

            // Collect existing section view names and properties in this project
            var existingSectionMap = new Dictionary<string, (string TypeName, double DepthMm)>(StringComparer.OrdinalIgnoreCase);
            var sectionViews = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSection))
                .Cast<ViewSection>()
                .Where(v => !v.IsTemplate && v.ViewType == ViewType.Section)
                .ToList();

            foreach (var sv in sectionViews)
            {
                var typeName = (doc.GetElement(sv.GetTypeId()) as ViewFamilyType)?.Name ?? "Building Section";
                double depthMm = 1500;
                try
                {
                    var farClip = sv.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
                    if (farClip != null && farClip.HasValue && farClip.AsDouble() > 0.01)
                    {
                        depthMm = farClip.AsDouble() * 304.8;
                    }
                }
                catch { }
                existingSectionMap[sv.Name] = (typeName, depthMm);
            }

            var window = new MainWindow(settings, availableSectionTypes, existingSectionMap);
            var accepted = window.ShowDialog() == true;
            if (!accepted) return Result.Cancelled;

            settings = window.ResultSettings;
            settingsStore.Save(settings);

            // 1. Check if elements are already pre-selected
            List<Element> selected = new();
            var selectedIds = uidoc.Selection.GetElementIds();
            if (selectedIds is not null && selectedIds.Count > 0)
            {
                selected = selectedIds
                    .Select(id => doc.GetElement(id))
                    .Where(e => IsValidModelElement(e, uidoc.ActiveView))
                    .GroupBy(e => e.Id)
                    .Select(g => g.First())
                    .ToList();
            }

            var service = new SectionCreationService();
            ViewSection result;

            if (selected.Count > 0)
            {
                result = service.Create(uidoc, selected, settings);
            }
            else
            {
                try
                {
                    var pickedRef = uidoc.Selection.PickObject(
                        ObjectType.PointOnElement,
                        "Click on any model element (host or linked) to place/replace the Magic Section.");

                    result = service.CreateAtReference(uidoc, pickedRef, settings);
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled;
                }
            }

            if (settings.ShowSuccessDialog)
            {
                TaskDialog.Show("Magic Section", $"Section created successfully.\n\nView: {result.Name}");
            }
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            var details = ex.InnerException != null 
                ? $"{ex.Message}\n\nDetails: {ex.InnerException.Message}" 
                : ex.Message;
            TaskDialog.Show("Magic Section — Error",
                "Magic Section could not complete the operation.\n\n" +
                details + "\n\nIf the issue continues, share this message with your add-in developer.");
            return Result.Failed;
        }
    }

    private static bool IsValidModelElement(Element? elem, View? activeView)
    {
        if (elem is null || elem.Category is null) return false;
        if (elem is View || elem is ViewSchedule) return false;

        var bbox = elem.get_BoundingBox(null) ?? (activeView is not null ? elem.get_BoundingBox(activeView) : null);
        return bbox is not null;
    }
}

internal sealed class SectionElementSelectionFilter : ISelectionFilter
{
    private readonly View? _activeView;

    public SectionElementSelectionFilter(View? activeView)
    {
        _activeView = activeView;
    }

    public bool AllowElement(Element elem)
    {
        if (elem is null || elem.Category is null) return false;
        if (elem is View || elem is ViewSchedule) return false;

        var bbox = elem.get_BoundingBox(null) ?? (_activeView is not null ? elem.get_BoundingBox(_activeView) : null);
        return bbox is not null;
    }

    public bool AllowReference(Reference reference, XYZ position) => true;
}
