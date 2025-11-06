using System;
using System.Windows;

namespace CameraDisplayHMI.App;
public class Program
{
    [STAThread]
    public static void Main()
    {
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
