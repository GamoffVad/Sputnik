#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

static partial class Checks
{
    internal static void CheckNotes(string output, string data)
    {
        CheckNoteModes(data);
        CheckNoteUndo(output);
        CheckTables(output);
    }

    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static object? Call(object target, string name, params object?[] args) =>
        target.GetType().GetMethod(name,Flags)!.Invoke(target,args);
    static T Field<T>(object target, string name) => (T)target.GetType().GetField(name,Flags)!.GetValue(target)!;
    static void Check(bool state, string error) { if (!state) throw new Exception(error); }
    static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
    {
        if (root is T value) yield return value;
        for (int i=0; i<VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
    }

    static void Layout(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        window.UpdateLayout();
    }

    static void Outside(Window window)
    {
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.ShowActivated=false;
        window.ShowInTaskbar=false;
        window.Topmost=false;
        window.Left=window.Top=-20000;
    }

    static void Render(FrameworkElement element, string file, double scale = 1)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * scale), (int)Math.Ceiling(element.ActualHeight * scale),
            96 * scale,96 * scale,PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(file+".png");
        encoder.Save(output);
    }

    static void Capture(Window window, string name)
    {
        Layout(window);
        if (window.Content is FrameworkElement element)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            if (element.RenderTransform is TranslateTransform slide && !slide.IsFrozen)
                slide.BeginAnimation(TranslateTransform.YProperty, null);
        }
        Render(window,name);
        foreach (var button in Find<Button>(window).Where(b=>b.IsVisible && b.ActualWidth>0))
        {
            var bounds=button.TransformToAncestor(window).TransformBounds(new Rect(button.RenderSize));
            Check(bounds.Left >= -1 && bounds.Right <= window.ActualWidth+1,
                $"OVERFLOW {name} {AutomationProperties.GetName(button)} {button.Content} {bounds}");
        }
    }
}
