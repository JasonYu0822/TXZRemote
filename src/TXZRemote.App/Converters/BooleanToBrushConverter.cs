using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

namespace TXZRemote.App.Converters;

public sealed class BooleanToBrushConverter : IValueConverter
{
    public Brush? TrueBrush { get; set; }

    public Brush? FalseBrush { get; set; }

    public object? Convert(
        object value,
        Type targetType,
        object parameter,
        string language)
    {
        return value is true ? TrueBrush : FalseBrush;
    }

    public object ConvertBack(
        object value,
        Type targetType,
        object parameter,
        string language)
    {
        throw new NotSupportedException();
    }
}
