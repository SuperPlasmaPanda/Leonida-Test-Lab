// The Lab's screens (Ltl.App.Wpf/Ui) are one set of files for both apps. They are written with WPF's names; this app gives
// those names to Avalonia's types, so the same code draws the same screens on Linux and on Windows.
//   Names.cs      which Avalonia type each WPF name is (this file)
//   Elements.cs   WPF's properties, methods and events that Avalonia names differently
//   Paint.cs, Shell.cs   pictures and shapes; what is asked of the desktop
//   Windowing.cs, Look.cs   WPF's window, its loop, its Visibility
//   Parts.cs      small WPF types Avalonia has no twin of
//   Xaml*.cs      reads the screens' own .xaml files (WPF's language), so the layouts are one set of files too
//   Base.axaml    the look WPF itself gives a control that the Lab does not restyle
// A name that is missing here stops the build: nothing is left out silently.

// layout and controls
global using UIElement = Avalonia.Controls.Control;
global using FrameworkElement = Avalonia.Controls.Control;
global using DependencyObject = Avalonia.AvaloniaObject;
global using DependencyProperty = Avalonia.AvaloniaProperty;
global using Visual = Avalonia.Visual;
global using Control = Avalonia.Controls.Primitives.TemplatedControl;
global using Window = Ltl.LabWindow;
global using Panel = Avalonia.Controls.Panel;
global using Grid = Avalonia.Controls.Grid;
global using RowDefinition = Avalonia.Controls.RowDefinition;
global using ColumnDefinition = Avalonia.Controls.ColumnDefinition;
global using GridLength = Avalonia.Controls.GridLength;
global using GridUnitType = Avalonia.Controls.GridUnitType;
global using GridSplitter = Avalonia.Controls.GridSplitter;
global using StackPanel = Avalonia.Controls.StackPanel;
global using DockPanel = Avalonia.Controls.DockPanel;
global using Dock = Avalonia.Controls.Dock;
global using WrapPanel = Avalonia.Controls.WrapPanel;
global using Canvas = Avalonia.Controls.Canvas;
global using UniformGrid = Avalonia.Controls.Primitives.UniformGrid;
global using Viewbox = Avalonia.Controls.Viewbox;
global using Border = Avalonia.Controls.Border;
global using TextBlock = Avalonia.Controls.TextBlock;
global using TextBox = Ltl.LabTextBox;
global using Image = Avalonia.Controls.Image;
global using ContentControl = Avalonia.Controls.ContentControl;
global using ContentPresenter = Avalonia.Controls.Presenters.ContentPresenter;
global using Button = Avalonia.Controls.Button;
global using ButtonBase = Avalonia.Controls.Button;
global using ToggleButton = Avalonia.Controls.Primitives.ToggleButton;
global using RadioButton = Avalonia.Controls.RadioButton;
global using CheckBox = Avalonia.Controls.CheckBox;
global using ComboBox = Avalonia.Controls.ComboBox;
global using ComboBoxItem = Avalonia.Controls.ComboBoxItem;
global using ItemsControl = Avalonia.Controls.ItemsControl;
global using ListView = Avalonia.Controls.ListBox;
global using ListBox = Avalonia.Controls.ListBox;
global using ListViewItem = Avalonia.Controls.ListBoxItem;
global using ListBoxItem = Avalonia.Controls.ListBoxItem;
global using TabControl = Avalonia.Controls.TabControl;
global using TabItem = Avalonia.Controls.TabItem;
global using ScrollViewer = Avalonia.Controls.ScrollViewer;
global using ScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility;
global using ScrollBar = Avalonia.Controls.Primitives.ScrollBar;
global using Slider = Avalonia.Controls.Slider;
global using Thumb = Avalonia.Controls.Primitives.Thumb;
global using ProgressBar = Avalonia.Controls.ProgressBar;
global using Popup = Avalonia.Controls.Primitives.Popup;
global using StretchDirection = Avalonia.Media.StretchDirection;
global using ContextMenu = Avalonia.Controls.ContextMenu;
global using MenuItem = Avalonia.Controls.MenuItem;
global using Separator = Avalonia.Controls.Separator;
global using ToolTip = Avalonia.Controls.ToolTip;
global using Orientation = Avalonia.Layout.Orientation;
global using HorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
global using VerticalAlignment = Avalonia.Layout.VerticalAlignment;
global using WindowState = Avalonia.Controls.WindowState;
global using WindowStartupLocation = Avalonia.Controls.WindowStartupLocation;
global using SizeToContent = Avalonia.Controls.SizeToContent;

// sizes and places
global using Thickness = Avalonia.Thickness;
global using CornerRadius = Avalonia.CornerRadius;
global using Point = Avalonia.Point;
global using Size = Avalonia.Size;
global using Rect = Avalonia.Rect;
global using Vector = Avalonia.Vector;

// text
global using Run = Avalonia.Controls.Documents.Run;
global using LineBreak = Avalonia.Controls.Documents.LineBreak;
global using Inline = Avalonia.Controls.Documents.Inline;
global using Span = Avalonia.Controls.Documents.Span;
global using Bold = Avalonia.Controls.Documents.Bold;
global using FontFamily = Avalonia.Media.FontFamily;
global using FontWeight = Avalonia.Media.FontWeight;
global using FontStyle = Avalonia.Media.FontStyle;
global using Typeface = Avalonia.Media.Typeface;
global using FormattedText = Avalonia.Media.FormattedText;
global using FlowDirection = Avalonia.Media.FlowDirection;
global using TextWrapping = Avalonia.Media.TextWrapping;
global using TextTrimming = Avalonia.Media.TextTrimming;
global using TextAlignment = Avalonia.Media.TextAlignment;
global using TextDecorations = Avalonia.Media.TextDecorations;

// drawing
global using Brush = Avalonia.Media.IBrush;
global using Brushes = Avalonia.Media.Brushes;
global using SolidColorBrush = Avalonia.Media.SolidColorBrush;
global using GradientStop = Avalonia.Media.GradientStop;
global using GradientStopCollection = Avalonia.Media.GradientStops;
global using ImageBrush = Avalonia.Media.ImageBrush;
global using VisualBrush = Avalonia.Media.VisualBrush;
global using Color = Avalonia.Media.Color;
global using Colors = Avalonia.Media.Colors;
global using Pen = Avalonia.Media.Pen;
global using DrawingContext = Avalonia.Media.DrawingContext;
global using Geometry = Avalonia.Media.Geometry;
global using RectangleGeometry = Avalonia.Media.RectangleGeometry;
global using EllipseGeometry = Avalonia.Media.EllipseGeometry;
global using StreamGeometry = Avalonia.Media.StreamGeometry;
global using Transform = Avalonia.Media.Transform;
global using TranslateTransform = Avalonia.Media.TranslateTransform;
global using ScaleTransform = Avalonia.Media.ScaleTransform;
global using RotateTransform = Avalonia.Media.RotateTransform;
global using TransformGroup = Avalonia.Media.TransformGroup;
global using Stretch = Avalonia.Media.Stretch;
global using PenLineCap = Avalonia.Media.PenLineCap;
global using PenLineJoin = Avalonia.Media.PenLineJoin;
global using PointCollection = Avalonia.Points;
global using DropShadowEffect = Avalonia.Media.DropShadowEffect;
global using Shape = Avalonia.Controls.Shapes.Shape;
global using Rectangle = Avalonia.Controls.Shapes.Rectangle;
global using Ellipse = Avalonia.Controls.Shapes.Ellipse;
global using Line = Avalonia.Controls.Shapes.Line;
global using Polyline = Avalonia.Controls.Shapes.Polyline;
global using Polygon = Avalonia.Controls.Shapes.Polygon;
global using ShapePath = Avalonia.Controls.Shapes.Path;
global using ImageSource = Avalonia.Media.Imaging.Bitmap;
global using BitmapSource = Avalonia.Media.Imaging.Bitmap;

// keys, pointer, time
global using Key = Avalonia.Input.Key;
global using ModifierKeys = Avalonia.Input.KeyModifiers;
global using KeyEventArgs = Avalonia.Input.KeyEventArgs;
global using Cursor = Avalonia.Input.Cursor;
global using DragDropEffects = Avalonia.Input.DragDropEffects;
global using Style = Avalonia.Styling.ControlTheme;
global using IAnimatable = Avalonia.AvaloniaObject;
global using RoutedEventArgs = Avalonia.Interactivity.RoutedEventArgs;
global using SizeChangedEventArgs = Avalonia.Controls.SizeChangedEventArgs;
global using TextChangedEventArgs = Avalonia.Controls.TextChangedEventArgs;
global using SelectionChangedEventArgs = Avalonia.Controls.SelectionChangedEventArgs;
global using ControlTemplate = Avalonia.Controls.Templates.IControlTemplate;
global using Dispatcher = Avalonia.Threading.Dispatcher;
global using DispatcherTimer = Avalonia.Threading.DispatcherTimer;
global using DispatcherPriority = Avalonia.Threading.DispatcherPriority;
global using ResourceDictionary = Avalonia.Controls.ResourceDictionary;
global using SizeChangedEventHandler = System.EventHandler<Avalonia.Controls.SizeChangedEventArgs>;
