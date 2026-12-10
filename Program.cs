using System;
using System.Windows.Forms;

namespace KatanaPowerToggle
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            DisplayManager.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
