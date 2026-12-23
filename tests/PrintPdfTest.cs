using System;
using System.Drawing.Printing;
using System.IO;
using System.Linq;

namespace NccamHoleCounter
{
    /// <summary>Prints a job's hole list and panel picture through "Microsoft Print to PDF" (real print path, no dialog).</summary>
    public static class PrintPdfTest
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length < 3)
            {
                Console.WriteLine("usage: PrintPdfTest <jobs folder> <job key> <out folder>");
                return 2;
            }
            TextFont font = TextFont.Parse(TextFont.DefaultDefinition);
            var progs = Directory.GetFiles(args[0]).Select(f => ExcellonParser.ParseFile(f, font)).Where(p => p.LooksLikeExcellon).ToList();
            JobGroup g = JobGroup.Group(progs).First(j => j.Key == args[1].ToLowerInvariant());
            Report job = Report.ForJob(g, new JobOptions());
            Directory.CreateDirectory(args[2]);
            PanelView view = new PanelView();
            view.SetPrograms(job.Programs);
            int rc = 0;
            rc |= Print(new ReportPrinter(job), Path.Combine(args[2], "hole list.pdf"));
            rc |= Print(new PicturePrinter(view, job), Path.Combine(args[2], "panel picture.pdf"));
            return rc;
        }

        static int Print(PrintDocument doc, string pdf)
        {
            try
            {
                if (File.Exists(pdf)) File.Delete(pdf);
                doc.PrinterSettings.PrinterName = "Microsoft Print to PDF";
                doc.PrinterSettings.PrintToFile = true;
                doc.PrinterSettings.PrintFileName = pdf;
                doc.PrintController = new StandardPrintController();
                doc.DefaultPageSettings.Margins = new Margins(50, 50, 50, 50);
                doc.Print();
                for (int i = 0; i < 50 && !File.Exists(pdf); i++) System.Threading.Thread.Sleep(100);
                Console.WriteLine(pdf + (File.Exists(pdf) ? "  " + new FileInfo(pdf).Length + " bytes" : "  NOT CREATED"));
                return File.Exists(pdf) ? 0 : 1;
            }
            catch (Exception ex)
            {
                Console.WriteLine(pdf + "  FAILED: " + ex.Message);
                return 1;
            }
        }
    }
}
