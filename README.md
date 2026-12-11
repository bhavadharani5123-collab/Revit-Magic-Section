# Magic Section — Revit 2025 starter implementation

A WPF-based Revit external command that creates a native section view around selected model elements.

## Defaults
- Section type: `Building Section`
- Orientation: `Automatic`
- Margin: `300 mm`
- Section depth: `1500 mm`
- Working view replacement: Enabled (replaces previous section with the same name)
- Visibility/Graphics preservation: Enabled (retains turned-off categories, linked models, and filters)
- Tab management: Closes previous section tab automatically
- Settings persistence: `%AppData%\JSE\MagicSection\settings.json`

## Requirements
- Autodesk Revit 2025
- Visual Studio 2022 with the .NET desktop development workload
- .NET 8 SDK
- Access to `RevitAPI.dll` and `RevitAPIUI.dll` in the Revit installation directory

## Build
1. Open `MagicSection.csproj` in Visual Studio.
2. If Revit is installed somewhere other than the default path, set the MSBuild property `RevitInstallPath` to its installation directory.
3. Build `Release | x64`.
4. Copy `bin\Release\net8.0-windows\MagicSection.dll` to a stable local folder, for example `%AppData%\Autodesk\Revit\Addins\2025\MagicSection\`.
5. Copy `MagicSection.addin.example` to `%AppData%\Autodesk\Revit\Addins\2025\MagicSection.addin` and update the `<Assembly>` path to the full path of the DLL. The `.addin` manifest must be directly inside the `2025` Addins folder; the DLL may be in a subfolder.
6. Restart Revit 2025. Run **Magic Section** from the **Magic Section** tab on the ribbon (or from Add-Ins > External Tools).

## Use
1. Open a project and click the **Magic Section** ribbon button.
2. Set the name/type/margin/depth and click **Create Section**.
3. If elements were preselected before starting the command, those elements are used. Otherwise, select elements in Revit and click Finish.
4. The add-in creates the new section framing the selected elements. If a section with that name already existed, it transfers all Visibility/Graphics settings (including turned-off categories and architectural linked models), closes the previous section view tab, removes the old section, assigns the exact section name, and activates the newly created section.

## Notes and limitations
- This is a source starter, not a compiled or Revit-tested binary. It must be built against the installed Revit API.
- The initial automatic orientation uses the dominant world-X/world-Y extent of the selected elements. For diagonal runs, rotated project coordinates, curved systems, or linked models, a later orientation engine should use actual location curves and/or transformed geometry.
- `Building Section` must exist as a Section `ViewFamilyType` in the project. If it does not, the command reports available section types rather than silently substituting another type.
- Bounding boxes are used to frame selected elements; this may include empty space for rotated or irregular geometry.
- Settings are saved when the user accepts the dialog, even if element picking is subsequently cancelled.
- Ribbon button is provided via `MagicSection.Application` on the `Magic Section` tab under the `Commands` panel with both 16x16 and 32x32 icons.
