// GARbro-macOS - Shared GUI/CLI Parameter Descriptor Model & minimal UI compatibility types
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.Collections.Generic;
using System.Globalization;

namespace GameRes.MacCompat.Parameters
{
    public enum ParameterFieldKind
    {
        Choice,
        Text,
        Password,
        Boolean,
        Integer,
        FilePath,
        Info,
    }

    public sealed class ParameterOption
    {
        public string Value { get; set; }
        public string Label { get; set; }
        public string Detail { get; set; }
    }

    public sealed class ParameterField
    {
        public string Key { get; set; }
        public string Label { get; set; }
        public string Description { get; set; }
        public ParameterFieldKind Kind { get; set; }
        public string DefaultValue { get; set; }
        public bool Required { get; set; }
        public bool ReadOnly { get; set; }
        public int? MinValue { get; set; }
        public int? MaxValue { get; set; }
        public string FileFilter { get; set; }
        /// <summary>
        /// Optional linkage: when this Choice field changes, copy its selected option's Value
        /// (or mapped value) into the target field key (e.g., Game Title ComboBox -> Password TextBox).
        /// </summary>
        public string LinkedTargetKey { get; set; }
        // A manual input is inactive when the user chooses a named preset.
        public string EnabledWhenEmptyKey { get; set; }
        public List<ParameterOption> Options { get; set; }
    }

    public sealed class ParameterFormDescriptor
    {
        public string FormatTag { get; set; }
        public string Title { get; set; }
        public string Notice { get; set; }
        public bool IsCreation { get; set; }
        public List<ParameterField> Fields { get; set; } = new List<ParameterField>();
    }

    /// <summary>
    /// Implemented by macOS parameter widgets so both SwiftUI native sheets and garbro-cli
    /// can inspect, render, validate, and populate format options without WPF/XAML.
    /// </summary>
    public interface IParameterFormProvider
    {
        ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation);
        void ApplyValues(IReadOnlyDictionary<string, string> values);
    }

    /// <summary>
    /// Lightweight headless value holders exposed to upstream ArcFormats GetOptions(widget) code.
    /// </summary>
    public sealed class ParamCombo
    {
        public object SelectedItem { get; set; }
        public object SelectedValue { get; set; }
        public int SelectedIndex { get; set; } = -1;
        public string Text { get; set; } = string.Empty;
        public System.Collections.IEnumerable ItemsSource { get; set; }
    }

    public sealed class ParamText
    {
        public string Text { get; set; } = string.Empty;
    }

    public sealed class ParamCheck
    {
        public bool? IsChecked { get; set; }
    }
}

namespace System.Windows.Data
{
    public interface IValueConverter
    {
        object Convert(object value, Type targetType, object parameter, CultureInfo culture);
        object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture);
    }
}

namespace System.Windows.Controls
{
    public class ValidationResult
    {
        public bool IsValid { get; }
        public object ErrorContent { get; }
        public static ValidationResult ValidResult { get; } = new ValidationResult(true, null);

        public ValidationResult(bool isValid, object errorContent)
        {
            IsValid = isValid;
            ErrorContent = errorContent;
        }
    }

    public abstract class ValidationRule
    {
        public abstract ValidationResult Validate(object value, CultureInfo cultureInfo);
    }
}

namespace System.Windows.Threading
{
    public sealed class Dispatcher { }
}
