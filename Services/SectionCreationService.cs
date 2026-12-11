using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MagicSection.Settings;

namespace MagicSection.Services;

public sealed class SectionCreationService
{
    private static ElementId? _lastCreatedSectionId;

    public ViewSection Create(UIDocument uidoc, IReadOnlyCollection<Element> elements, SectionSettings settings)
    {
        return CreateInternal(uidoc.Document, uidoc, elements, null, settings);
    }

    public ViewSection CreateAtReference(UIDocument uidoc, Reference pickedRef, SectionSettings settings)
    {
        return CreateInternal(uidoc.Document, uidoc, null, pickedRef, settings);
    }

    public ViewSection Create(Document doc, IReadOnlyCollection<Element> elements, SectionSettings settings)
    {
        return CreateInternal(doc, null, elements, null, settings);
    }

    private static ViewSection CreateInternal(
        Document doc,
        UIDocument? uidoc,
        IReadOnlyCollection<Element>? elements,
        Reference? pickedRef,
        SectionSettings settings)
    {
        if (doc.IsReadOnly) throw new InvalidOperationException("The active document is read-only.");
        if (settings.MarginMm < 0 || settings.DepthMm <= 0)
            throw new InvalidOperationException("Margin must be zero or greater and depth must be greater than zero.");

        var targetName = string.IsNullOrWhiteSpace(settings.SectionName)
            ? "Magic Section"
            : settings.SectionName.Trim();

        // 1. Look up existing section to replace or inherit geometry/settings from
        ViewSection? existingSection = null;
        if (settings.ReplaceExistingSection)
        {
            existingSection = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSection))
                .Cast<ViewSection>()
                .FirstOrDefault(v => !v.IsTemplate && string.Equals(v.Name, targetName, StringComparison.OrdinalIgnoreCase));

            if (existingSection is null && _lastCreatedSectionId is not null && _lastCreatedSectionId != ElementId.InvalidElementId)
            {
                if (doc.GetElement(_lastCreatedSectionId) is ViewSection lastView && !lastView.IsTemplate)
                {
                    existingSection = lastView;
                }
            }
        }

        EnrolledSectionInfo? enrolledInfo = existingSection is not null
            ? GetEnrolledSectionInfo(existingSection)
            : null;

        // Resolve ViewFamilyType (prefer enrolled section's type if available)
        ViewFamilyType? type = null;
        if (enrolledInfo?.ViewFamilyTypeId is not null && enrolledInfo.ViewFamilyTypeId != ElementId.InvalidElementId)
        {
            type = doc.GetElement(enrolledInfo.ViewFamilyTypeId) as ViewFamilyType;
        }

        if (type is null)
        {
            type = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType))
                .Cast<ViewFamilyType>()
                .FirstOrDefault(vft => vft.ViewFamily == ViewFamily.Section &&
                    string.Equals(vft.Name, settings.SectionFamilyType, StringComparison.OrdinalIgnoreCase))
                ?? new FilteredElementCollector(doc)
                    .OfClass(typeof(ViewFamilyType))
                    .Cast<ViewFamilyType>()
                    .FirstOrDefault(vft => vft.ViewFamily == ViewFamily.Section);
        }

        if (type is null)
        {
            var available = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                .Where(v => v.ViewFamily == ViewFamily.Section).Select(v => v.Name).Distinct().OrderBy(n => n);
            throw new InvalidOperationException(
                $"Section family type '{settings.SectionFamilyType}' was not found in this project.\n\n" +
                "Available section types:\n" + string.Join("\n", available));
        }

        List<XYZ> worldCorners = new();
        Element? primaryElement = null;

        // 2. If multiple elements were pre-selected
        if (elements is not null && elements.Count > 0)
        {
            primaryElement = elements.First();
            var boxes = elements
                .Select(e => e.get_BoundingBox(null) ?? (doc.ActiveView is not null ? e.get_BoundingBox(doc.ActiveView) : null))
                .Where(b => b is not null)
                .Cast<BoundingBoxXYZ>()
                .ToList();

            if (boxes.Count > 0)
            {
                worldCorners = boxes.SelectMany(b => GetWorldCorners(b, b.Transform)).ToList();
            }
        }
        // 3. If user clicked on a model element (host or linked element / point)
        else if (pickedRef is not null)
        {
            XYZ clickPoint = pickedRef.GlobalPoint;
            Element? hostElement = doc.GetElement(pickedRef.ElementId);
            Element? targetElement = hostElement;
            Transform linkTransform = Transform.Identity;

            if (hostElement is RevitLinkInstance linkInstance)
            {
                linkTransform = linkInstance.GetTotalTransform();
                var linkDoc = linkInstance.GetLinkDocument();
                if (linkDoc is not null && pickedRef.LinkedElementId != ElementId.InvalidElementId)
                {
                    var linkedElement = linkDoc.GetElement(pickedRef.LinkedElementId);
                    if (linkedElement is not null)
                    {
                        targetElement = linkedElement;
                    }
                }
            }

            primaryElement = targetElement;

            if (targetElement is not null)
            {
                BoundingBoxXYZ? bbox = targetElement.get_BoundingBox(null) ??
                    (uidoc?.ActiveView is not null ? targetElement.get_BoundingBox(uidoc.ActiveView) : null);

                if (bbox is not null)
                {
                    Transform totalElemTransform = linkTransform * (bbox.Transform ?? Transform.Identity);
                    var corners = GetWorldCorners(bbox, totalElemTransform).ToList();

                    double sizeX = corners.Max(p => p.X) - corners.Min(p => p.X);
                    double sizeY = corners.Max(p => p.Y) - corners.Min(p => p.Y);
                    double sizeZ = corners.Max(p => p.Z) - corners.Min(p => p.Z);

                    // Use element bounds if reasonably sized (under ~25m / 82ft)
                    if (sizeX < 82.0 && sizeY < 82.0 && sizeZ < 82.0 && (sizeX > 0.01 || sizeY > 0.01 || sizeZ > 0.01))
                    {
                        worldCorners = corners;
                    }
                }
            }

            // Fallback for massive elements (e.g. floors/links) or point clicks: center directly at click point
            if (worldCorners.Count == 0 && clickPoint is not null)
            {
                double halfWidth = MmToFeet(Math.Max(settings.MarginMm, 1200.0));
                double halfHeight = MmToFeet(1500.0);

                worldCorners = new List<XYZ>
                {
                    new XYZ(clickPoint.X - halfWidth, clickPoint.Y - halfWidth, clickPoint.Z - halfHeight),
                    new XYZ(clickPoint.X + halfWidth, clickPoint.Y + halfWidth, clickPoint.Z + halfHeight)
                };
            }
        }

        if (worldCorners.Count == 0)
        {
            throw new InvalidOperationException("Could not determine section placement from the selection.");
        }

        var worldMin = new XYZ(worldCorners.Min(p => p.X), worldCorners.Min(p => p.Y), worldCorners.Min(p => p.Z));
        var worldMax = new XYZ(worldCorners.Max(p => p.X), worldCorners.Max(p => p.Y), worldCorners.Max(p => p.Z));
        var center = (worldMin + worldMax) * 0.5;

        // Determine base view directions from active view (ensures screen-aligned horizontal and vertical)
        XYZ viewRight = XYZ.BasisX;
        XYZ viewUp = XYZ.BasisY;
        if (uidoc?.ActiveView is not null)
        {
            var vr = uidoc.ActiveView.RightDirection;
            var vu = uidoc.ActiveView.UpDirection;
            var vr2d = new XYZ(vr.X, vr.Y, 0);
            var vu2d = new XYZ(vu.X, vu.Y, 0);
            if (vr2d.GetLength() > 0.01) viewRight = vr2d.Normalize();
            if (vu2d.GetLength() > 0.01) viewUp = vu2d.Normalize();
        }

        XYZ right;
        XYZ up = XYZ.BasisZ;
        XYZ viewDirection;
        double minX, maxX, minY, maxY, halfDepth;

        bool followEnrolledOrientation = enrolledInfo is not null &&
            (settings.Orientation.Equals("Follow Enrolled Section", StringComparison.OrdinalIgnoreCase) ||
             (settings.FollowEnrolledSectionGeometry &&
              !settings.Orientation.StartsWith("Horizontal", StringComparison.OrdinalIgnoreCase) &&
              !settings.Orientation.StartsWith("Vertical", StringComparison.OrdinalIgnoreCase) &&
              !settings.Orientation.StartsWith("Perpendicular", StringComparison.OrdinalIgnoreCase) &&
              !settings.Orientation.StartsWith("Parallel", StringComparison.OrdinalIgnoreCase) &&
              !settings.Orientation.StartsWith("Automatic", StringComparison.OrdinalIgnoreCase)));

        if (followEnrolledOrientation && enrolledInfo is not null)
        {
            right = enrolledInfo.Transform.BasisX.Normalize();
            up = enrolledInfo.Transform.BasisY.Normalize();
            viewDirection = enrolledInfo.Transform.BasisZ.Normalize();
        }
        else
        {
            XYZ? elementDir = TryGetElementDirection(primaryElement);

            if (settings.Orientation.StartsWith("Vertical", StringComparison.OrdinalIgnoreCase))
            {
                right = viewUp;
            }
            else if (settings.Orientation.StartsWith("Perpendicular", StringComparison.OrdinalIgnoreCase) && elementDir is not null)
            {
                var cross = elementDir.CrossProduct(XYZ.BasisZ);
                right = cross.GetLength() > 0.01 ? cross.Normalize() : viewRight;
            }
            else if (settings.Orientation.StartsWith("Parallel", StringComparison.OrdinalIgnoreCase) && elementDir is not null)
            {
                right = elementDir;
            }
            else if (settings.Orientation.StartsWith("Horizontal", StringComparison.OrdinalIgnoreCase))
            {
                right = viewRight;
            }
            else
            {
                // Automatic: project corners into active view's screen coordinate system
                double spanX = worldCorners.Max(p => p.DotProduct(viewRight)) - worldCorners.Min(p => p.DotProduct(viewRight));
                double spanY = worldCorners.Max(p => p.DotProduct(viewUp)) - worldCorners.Min(p => p.DotProduct(viewUp));

                if (spanY > spanX * 1.2)
                {
                    right = viewUp;
                }
                else
                {
                    right = viewRight;
                }
            }

            up = XYZ.BasisZ;
            viewDirection = right.CrossProduct(up).Normalize();
        }

        var transform = Transform.Identity;
        transform.Origin = center;
        transform.BasisX = right;
        transform.BasisY = up;
        transform.BasisZ = viewDirection;

        var local = worldCorners.Select(p => transform.Inverse.OfPoint(p)).ToList();

        if (enrolledInfo is not null && settings.FollowEnrolledSectionGeometry && followEnrolledOrientation)
        {
            double halfWidth = enrolledInfo.WidthFeet / 2.0;
            double halfHeight = enrolledInfo.HeightFeet / 2.0;
            halfDepth = enrolledInfo.DepthFeet / 2.0;

            minX = -halfWidth;
            maxX = halfWidth;
            minY = -halfHeight;
            maxY = halfHeight;
        }
        else
        {
            minX = local.Min(p => p.X) - MmToFeet(settings.MarginMm);
            maxX = local.Max(p => p.X) + MmToFeet(settings.MarginMm);
            minY = local.Min(p => p.Y) - MmToFeet(settings.MarginMm);
            maxY = local.Max(p => p.Y) + MmToFeet(settings.MarginMm);

            if (enrolledInfo is not null && settings.FollowEnrolledSectionGeometry && enrolledInfo.DepthFeet > 0.01)
            {
                halfDepth = enrolledInfo.DepthFeet / 2.0;
            }
            else
            {
                halfDepth = MmToFeet(settings.DepthMm) / 2.0;
            }

            if (maxX - minX < 0.01 || maxY - minY < 0.01)
            {
                minX = -MmToFeet(1000);
                maxX = MmToFeet(1000);
                minY = -MmToFeet(1500);
                maxY = MmToFeet(1500);
            }
        }

        var sectionBox = new BoundingBoxXYZ
        {
            Transform = transform,
            Min = new XYZ(minX, minY, -halfDepth),
            Max = new XYZ(maxX, maxY, halfDepth)
        };

        for (var i = 0; i < 3; i++)
        {
            sectionBox.set_MinEnabled(i, true);
            sectionBox.set_MaxEnabled(i, true);
        }

        ViewSection newSection;
        View? tempTemplate = null;
        ElementId? assignedTemplateId = null;

        // Transaction 1: Create new section and transfer Visibility/Graphics & display properties
        using (var tx1 = new Transaction(doc, "Magic Section — Create Section"))
        {
            tx1.Start();
            try
            {
                if (existingSection is not null && settings.PreserveVisibilityGraphics)
                {
                    if (existingSection.ViewTemplateId != ElementId.InvalidElementId)
                    {
                        assignedTemplateId = existingSection.ViewTemplateId;
                    }
                    else if (existingSection.IsViewValidForTemplateCreation())
                    {
                        try
                        {
                            tempTemplate = existingSection.CreateViewTemplate();
                        }
                        catch
                        {
                            tempTemplate = null;
                        }
                    }
                }

                newSection = ViewSection.CreateSection(doc, type.Id, sectionBox);
                newSection.Name = $"{targetName}_{Guid.NewGuid():N}";

                // Set View Depth / Far Clip Offset parameter
                try
                {
                    var farClip = newSection.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
                    if (farClip != null && !farClip.IsReadOnly)
                    {
                        double targetDepthFeet = enrolledInfo is not null && settings.FollowEnrolledSectionGeometry
                            ? enrolledInfo.DepthFeet
                            : MmToFeet(settings.DepthMm);
                        if (targetDepthFeet > 0.001)
                        {
                            farClip.Set(targetDepthFeet);
                        }
                    }
                }
                catch { }

                if (enrolledInfo is not null && enrolledInfo.FarClipActive)
                {
                    try
                    {
                        var activeFar = newSection.get_Parameter(BuiltInParameter.VIEWER_BOUND_ACTIVE_FAR);
                        if (activeFar != null && !activeFar.IsReadOnly)
                        {
                            activeFar.Set(1);
                        }
                    }
                    catch { }
                }

                if (assignedTemplateId is not null && assignedTemplateId != ElementId.InvalidElementId)
                {
                    try
                    {
                        newSection.ViewTemplateId = assignedTemplateId;
                    }
                    catch { }
                }
                else if (tempTemplate is not null)
                {
                    try
                    {
                        newSection.ApplyViewTemplateParameters(tempTemplate);
                        doc.Delete(tempTemplate.Id);
                    }
                    catch { }
                }
                else if (existingSection is not null && settings.PreserveVisibilityGraphics)
                {
                    CopyVisibilitySettingsManual(existingSection, newSection, doc);
                }

                if (existingSection is not null && settings.PreserveVisibilityGraphics)
                {
                    CopyBasicViewProperties(existingSection, newSection);
                }

                tx1.Commit();
            }
            catch
            {
                if (tx1.GetStatus() == TransactionStatus.Started) tx1.RollBack();
                throw;
            }
        }

        // Switch active view and close previous section tab in Revit UI (outside transactions)
        if (uidoc is not null && settings.ActivateCreatedView)
        {
            try
            {
                uidoc.ActiveView = newSection;
            }
            catch { }
        }

        if (uidoc is not null && existingSection is not null && settings.ClosePreviousView)
        {
            try
            {
                var openUiViews = uidoc.GetOpenUIViews();
                foreach (var uiView in openUiViews)
                {
                    if (uiView.ViewId == existingSection.Id)
                    {
                        try { uiView.Close(); } catch { }
                    }
                }
            }
            catch { }
        }

        // Transaction 2: Remove previous section and assign the final target view name
        using (var tx2 = new Transaction(doc, "Magic Section — Finalize View"))
        {
            tx2.Start();
            try
            {
                if (existingSection is not null && settings.ReplaceExistingSection)
                {
                    try
                    {
                        doc.Delete(existingSection.Id);
                    }
                    catch
                    {
                        try { existingSection.Name = $"{targetName}_old_{Guid.NewGuid():N}"; } catch { }
                    }
                }

                try
                {
                    newSection.Name = targetName;
                }
                catch
                {
                    newSection.Name = MakeUniqueViewName(doc, targetName);
                }

                tx2.Commit();
            }
            catch
            {
                if (tx2.GetStatus() == TransactionStatus.Started) tx2.RollBack();
                throw;
            }
        }

        _lastCreatedSectionId = newSection.Id;
        return newSection;
    }

    private static void CopyBasicViewProperties(ViewSection source, ViewSection target)
    {
        try { if (target.Scale != source.Scale) target.Scale = source.Scale; } catch { }
        try { if (target.DetailLevel != source.DetailLevel) target.DetailLevel = source.DetailLevel; } catch { }
        try { if (target.DisplayStyle != source.DisplayStyle) target.DisplayStyle = source.DisplayStyle; } catch { }
        try { if (target.Discipline != source.Discipline) target.Discipline = source.Discipline; } catch { }
    }

    private static void CopyVisibilitySettingsManual(ViewSection source, ViewSection target, Document doc)
    {
        try
        {
            var categories = doc.Settings.Categories;
            foreach (Category cat in categories)
            {
                try
                {
                    if (source.CanCategoryBeHidden(cat.Id) && target.CanCategoryBeHidden(cat.Id))
                    {
                        target.SetCategoryHidden(cat.Id, source.GetCategoryHidden(cat.Id));
                    }
                    var overrides = source.GetCategoryOverrides(cat.Id);
                    if (overrides is not null)
                    {
                        target.SetCategoryOverrides(cat.Id, overrides);
                    }
                }
                catch { }
            }
        }
        catch { }

        try
        {
            var filters = source.GetFilters();
            foreach (var filterId in filters)
            {
                try
                {
                    target.AddFilter(filterId);
                    target.SetFilterVisibility(filterId, source.GetFilterVisibility(filterId));
                    target.SetFilterOverrides(filterId, source.GetFilterOverrides(filterId));
                }
                catch { }
            }
        }
        catch { }

        try
        {
            var linkInstances = new FilteredElementCollector(doc)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>()
                .ToList();

            foreach (var link in linkInstances)
            {
                try
                {
                    var linkSettings = source.GetLinkOverrides(link.Id);
                    if (linkSettings is not null)
                    {
                        target.SetLinkOverrides(link.Id, linkSettings);
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private static IEnumerable<XYZ> GetWorldCorners(BoundingBoxXYZ box, Transform? transform = null)
    {
        var t = transform ?? (box.Transform ?? Transform.Identity);
        for (var x = 0; x <= 1; x++)
        for (var y = 0; y <= 1; y++)
        for (var z = 0; z <= 1; z++)
        {
            var p = new XYZ(
                x == 0 ? box.Min.X : box.Max.X,
                y == 0 ? box.Min.Y : box.Max.Y,
                z == 0 ? box.Min.Z : box.Max.Z);
            yield return t.OfPoint(p);
        }
    }

    private static double MmToFeet(double mm) => mm / 304.8;

    private static XYZ? TryGetElementDirection(Element? elem)
    {
        if (elem is null) return null;

        if (elem.Location is LocationCurve locCurve && locCurve.Curve != null)
        {
            var curve = locCurve.Curve;
            var p0 = curve.GetEndPoint(0);
            var p1 = curve.GetEndPoint(1);
            var dir = p1 - p0;
            var dir2d = new XYZ(dir.X, dir.Y, 0);
            if (dir2d.GetLength() > 0.001)
            {
                return dir2d.Normalize();
            }
        }

        if (elem is FamilyInstance fi)
        {
            var facing = fi.FacingOrientation;
            var facing2d = new XYZ(facing.X, facing.Y, 0);
            if (facing2d.GetLength() > 0.001)
            {
                return facing2d.Normalize();
            }
            var hand = fi.HandOrientation;
            var hand2d = new XYZ(hand.X, hand.Y, 0);
            if (hand2d.GetLength() > 0.001)
            {
                return hand2d.Normalize();
            }
        }

        return null;
    }

    internal sealed class EnrolledSectionInfo
    {
        public Transform Transform { get; set; } = Transform.Identity;
        public double WidthFeet { get; set; }
        public double HeightFeet { get; set; }
        public double DepthFeet { get; set; }
        public ElementId? ViewFamilyTypeId { get; set; }
        public bool FarClipActive { get; set; }
    }

    private static EnrolledSectionInfo? GetEnrolledSectionInfo(ViewSection section)
    {
        try
        {
            var box = section.CropBox;
            if (box is null) return null;

            var t = box.Transform ?? Transform.Identity;
            double width = Math.Abs(box.Max.X - box.Min.X);
            double height = Math.Abs(box.Max.Y - box.Min.Y);
            double depth = Math.Abs(box.Max.Z - box.Min.Z);

            var farClipParam = section.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
            if (farClipParam != null && farClipParam.HasValue && farClipParam.AsDouble() > 0.001)
            {
                depth = farClipParam.AsDouble();
            }

            var farActiveParam = section.get_Parameter(BuiltInParameter.VIEWER_BOUND_ACTIVE_FAR);
            bool farClipActive = farActiveParam != null && farActiveParam.HasValue && farActiveParam.AsInteger() > 0;

            if (width < 0.01) width = MmToFeet(1500);
            if (height < 0.01) height = MmToFeet(2000);
            if (depth < 0.01) depth = MmToFeet(1500);

            return new EnrolledSectionInfo
            {
                Transform = t,
                WidthFeet = width,
                HeightFeet = height,
                DepthFeet = depth,
                ViewFamilyTypeId = section.GetTypeId(),
                FarClipActive = farClipActive
            };
        }
        catch
        {
            return null;
        }
    }

    private static string MakeUniqueViewName(Document doc, string baseName)
    {
        var existing = new FilteredElementCollector(doc)
            .OfClass(typeof(View)).Cast<View>()
            .Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!existing.Contains(baseName)) return baseName;
        for (var i = 2; i < 10000; i++)
        {
            var candidate = $"{baseName} ({i})";
            if (!existing.Contains(candidate)) return candidate;
        }
        throw new InvalidOperationException("Could not generate a unique section view name.");
    }
}
