using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using MagicSection.Settings;

namespace MagicSection.UI;

public partial class MainWindow : Window
{
    public SectionSettings ResultSettings { get; private set; }
    private readonly Dictionary<string, (string TypeName, double DepthMm)> _enrolledSections = new(StringComparer.OrdinalIgnoreCase);

    public MainWindow(
        SectionSettings settings,
        IEnumerable<string>? availableSectionTypes = null,
        IReadOnlyDictionary<string, (string TypeName, double DepthMm)>? existingSections = null)
    {
        InitializeComponent();
        ResultSettings = settings;

        if (existingSections is not null)
        {
            foreach (var kvp in existingSections.Where(k => !string.IsNullOrWhiteSpace(k.Key)))
            {
                _enrolledSections[kvp.Key] = kvp.Value;
                SectionNameCombo.Items.Add(kvp.Key);
            }
        }

        if (availableSectionTypes is not null && availableSectionTypes.Any())
        {
            SectionTypeCombo.Items.Clear();
            foreach (var typeName in availableSectionTypes)
            {
                SectionTypeCombo.Items.Add(new ComboBoxItem { Content = typeName });
            }
        }

        SectionNameCombo.Text = settings.SectionName;
        SelectComboItem(SectionTypeCombo, settings.SectionFamilyType);

        var orientationToSelect = settings.Orientation;
        if (string.IsNullOrWhiteSpace(orientationToSelect) || orientationToSelect.Equals("Automatic", StringComparison.OrdinalIgnoreCase))
        {
            orientationToSelect = "Automatic (View-aligned)";
        }
        SelectComboItem(OrientationCombo, orientationToSelect);

        MarginBox.Text = settings.MarginMm.ToString(CultureInfo.InvariantCulture);
        DepthBox.Text = settings.DepthMm.ToString(CultureInfo.InvariantCulture);
        ReplaceExistingCheck.IsChecked = settings.ReplaceExistingSection;
        FollowEnrolledCheck.IsChecked = settings.FollowEnrolledSectionGeometry;
        PreserveVgCheck.IsChecked = settings.PreserveVisibilityGraphics;
        ClosePreviousCheck.IsChecked = settings.ClosePreviousView;

        UpdateEnrolledStatus();

        SectionNameCombo.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(UpdateEnrolledStatus);
        SectionNameCombo.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
            new TextChangedEventHandler((_, _) => UpdateEnrolledStatus()));
    }

    private void UpdateEnrolledStatus()
    {
        var currentName = SectionNameCombo.Text?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(currentName) && _enrolledSections.TryGetValue(currentName, out var details))
        {
            EnrolledSectionStatus.Text = $"✓ Enrolled section found — inherited depth: {details.DepthMm:F0} mm, type: {details.TypeName}";
            EnrolledSectionStatus.Visibility = System.Windows.Visibility.Visible;
            FollowEnrolledCheck.IsEnabled = true;

            // Auto-populate depth and type from enrolled section if not manually changed
            DepthBox.Text = details.DepthMm.ToString("F0", CultureInfo.InvariantCulture);
            SelectComboItem(SectionTypeCombo, details.TypeName);
        }
        else
        {
            EnrolledSectionStatus.Visibility = System.Windows.Visibility.Collapsed;
        }
    }

    private static void SelectComboItem(ComboBox combo, string value)
    {
        foreach (var item in combo.Items)
        {
            var text = item is ComboBoxItem cbi ? cbi.Content?.ToString() : item?.ToString();
            if (string.Equals(text, value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0 && combo.SelectedIndex < 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        var sectionName = SectionNameCombo.Text?.Trim();
        if (string.IsNullOrWhiteSpace(sectionName))
        {
            MessageBox.Show(this, "Enter or select a section name.", "Magic Section", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!double.TryParse(MarginBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var margin) ||
            double.IsInfinity(margin) || double.IsNaN(margin) || margin < 0)
        {
            MessageBox.Show(this, "Margin must be a valid number greater than or equal to zero.", "Invalid margin", MessageBoxButton.OK, MessageBoxImage.Warning);
            MarginBox.Focus(); return;
        }
        if (!double.TryParse(DepthBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var depth) ||
            double.IsInfinity(depth) || double.IsNaN(depth) || depth <= 0)
        {
            MessageBox.Show(this, "Section depth must be a valid number greater than zero.", "Invalid depth", MessageBoxButton.OK, MessageBoxImage.Warning);
            DepthBox.Focus(); return;
        }

        var selectedType = (SectionTypeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString()
            ?? SectionTypeCombo.Text;
        if (string.IsNullOrWhiteSpace(selectedType))
        {
            selectedType = "Building Section";
        }

        var selectedOrientation = (OrientationCombo.SelectedItem as ComboBoxItem)?.Content?.ToString()
            ?? OrientationCombo.Text;
        if (string.IsNullOrWhiteSpace(selectedOrientation))
        {
            selectedOrientation = "Automatic";
        }

        ResultSettings = new SectionSettings
        {
            SectionName = sectionName,
            SectionFamilyType = selectedType,
            Orientation = selectedOrientation,
            MarginMm = margin,
            DepthMm = depth,
            ReplaceExistingSection = ReplaceExistingCheck.IsChecked ?? true,
            FollowEnrolledSectionGeometry = FollowEnrolledCheck.IsChecked ?? true,
            PreserveVisibilityGraphics = PreserveVgCheck.IsChecked ?? true,
            ClosePreviousView = ClosePreviousCheck.IsChecked ?? true,
            ShowSuccessDialog = ResultSettings.ShowSuccessDialog
        };
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
