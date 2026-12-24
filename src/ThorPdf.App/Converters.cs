using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace ThorPdf.App;

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>El valor de una enumeración como posición en una lista, y al revés.</summary>
public sealed class EnumIndexConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is Enum ? System.Convert.ToInt32(value, culture) : 0;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        targetType.IsEnum && value is int index && index >= 0 ? Enum.ToObject(targetType, index) : Binding.DoNothing;
}
