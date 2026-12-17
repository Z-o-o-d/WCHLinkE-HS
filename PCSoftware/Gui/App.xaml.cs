global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
global using System.Runtime.InteropServices;
global using System.Threading.Tasks;
global using System.Windows;
global using System.Windows.Automation;
global using System.Windows.Controls;
global using System.Windows.Controls.Primitives;
global using System.Windows.Media;
global using System.Windows.Threading;
global using H=System.Windows.HorizontalAlignment;
global using V=System.Windows.VerticalAlignment;
global using LinkE;

namespace System.Runtime.CompilerServices
{
    // Support C# records on the in-box .NET Framework.
    internal static class IsExternalInit {}
}

namespace LinkEGui
{
    public partial class App : Application
    {
        public static bool Dark { get; private set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            bool dark=false;
            try{
                dark=Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme",1) is int value && value==0;
            }catch(System.Security.SecurityException){}
            SetTheme(dark);
        }
        internal static void SetTheme(bool dark)
        {
            Dark=dark;
            void Brush(string key,string light,string night)
            {
                var color=(Color)ColorConverter.ConvertFromString(dark?night:light);
                var brush=new SolidColorBrush(color);
                brush.Freeze();
                Current.Resources[key]=brush;
            }
            Brush("Page","#F2F5F9","#1E2024");
            Brush("CardFill","#FFFFFF","#2B2D31");
            Brush("Stroke","#DCE3EC","#43474F");
            Brush("Text","#172334","#F3F5F8");
            Brush("HistoryText","#73767D","#A0A4AA");
            Brush("MinorText","#506079","#C6CBD4");
            Brush("Field","#F6F8FC","#383B42");
            Brush("Accent","#006AC5","#78C5FF");
            Brush("OnAccent","#FFFFFF","#102336");
        }
    }

    public sealed class ToggleSwitch : ToggleButton
    {
        public bool IsOn { get=>IsChecked==true; set=>IsChecked=value; }
        public event RoutedEventHandler Toggled
        {
            add { Checked+=value; Unchecked+=value; }
            remove { Checked-=value; Unchecked-=value; }
        }
    }
}
