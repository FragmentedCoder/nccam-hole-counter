using System;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("NCCAM Hole Counter")]
[assembly: AssemblyProduct("NCCAM Hole Counter")]
[assembly: AssemblyDescription("Counts the holes in NC-CAM drill and mill programs per tool and hole size.")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace NccamHoleCounter
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(args));
        }
    }
}
