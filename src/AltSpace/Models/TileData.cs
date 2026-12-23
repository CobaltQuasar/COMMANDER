using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace AltSpace.Models;

public class TileData
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public string? AccentColor { get; set; }
    public int Column { get; set; } = -1;
    public int Row { get; set; } = -1;
}

public class TileItem : INotifyPropertyChanged
{
    private int _column = -1;
    private int _row = -1;

    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public string? AccentColor { get; set; }
    public ImageSource? Icon { get; set; }

    public int Column
    {
        get => _column;
        set
        {
            if (_column != value)
            {
                _column = value;
                OnPropertyChanged();
            }
        }
    }

    public int Row
    {
        get => _row;
        set
        {
            if (_row != value)
            {
                _row = value;
                OnPropertyChanged();
            }
        }
    }

    public Brush AccentBrush
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(AccentColor))
            {
                try
                {
                    var color = (Color)ColorConverter.ConvertFromString(AccentColor);
                    var brush = new SolidColorBrush(color);
                    brush.Freeze();
                    return brush;
                }
                catch
                {
                }
            }

            var def = new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD7));
            def.Freeze();
            return def;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public TileData ToData() => new()
    {
        Name = Name,
        Path = Path,
        Arguments = Arguments,
        WorkingDirectory = WorkingDirectory,
        AccentColor = AccentColor,
        Column = Column,
        Row = Row
    };

    public static TileItem FromData(TileData d, ImageSource? icon) => new()
    {
        Name = d.Name,
        Path = d.Path,
        Arguments = d.Arguments,
        WorkingDirectory = d.WorkingDirectory,
        AccentColor = d.AccentColor,
        Icon = icon,
        Column = d.Column,
        Row = d.Row
    };
}
