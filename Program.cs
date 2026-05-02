using System;
using System.Windows.Forms;
using MultiAgentOllamaWinForms.Forms;

namespace MultiAgentOllamaWinForms;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
