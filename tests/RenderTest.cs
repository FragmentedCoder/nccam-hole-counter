using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.Linq;

namespace NccamHoleCounter
{
    /// <summary>Renders the panel picture and the print pages to PNG files (for checking without the UI).</summary>
    public static class RenderTest
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length < 3)
            {
                Console.WriteLine("usage: RenderTest <jobs folder> <job key> <out folder> [tool to highlight in first program]");
                return 2;
            }
            TextFont font = TextFont.Parse(TextFont.DefaultDefinition);
            var progs = Directory.GetFiles(args[0]).Select(f => ExcellonParser.ParseFile(f, font)).Where(p => p.LooksLikeExcellon).ToList();
            JobGroup g = JobGroup.Group(progs).First(j => j.Key == args[1].ToLowerInvariant());
            Report job = Report.ForJob(g, new JobOptions());
            Directory.CreateDirectory(args[2]);

            PanelView view = new PanelView();
            view.SetPrograms(job.Programs);
            Save(view, Path.Combine(args[2], "picture.png"));
            if (args.Length > 3)
            {
                view.HighlightProgram = job.Programs[0];
                view.HighlightTool = int.Parse(args[3]);
                Save(view, Path.Combine(args[2], "picture_T" + args[3] + ".png"));
                view.ClearHighlight();
            }

            File.WriteAllText(Path.Combine(args[2], "job.csv"), job.ToCsv(), new System.Text.UTF8Encoding(true));
            SavePages(new ReportPrinter(job), Path.Combine(args[2], "list"));
            SavePages(new PicturePrinter(view, job), Path.Combine(args[2], "printpicture"));
            Console.WriteLine("written to " + args[2]);
            return 0;
        }

        static void Save(PanelView view, string path)
        {
            using (Bitmap bmp = new Bitmap(1100, 1400))
            using (Graphics gr = Graphics.FromImage(bmp))
            {
                gr.Clear(Palette.Plane);
                view.RenderFitted(gr, new RectangleF(0, 0, bmp.Width, bmp.Height));
                bmp.Save(path, ImageFormat.Png);
            }
        }

        static void SavePages(PrintDocument doc, string prefix)
        {
            try
            {
                PreviewPrintController pc = new PreviewPrintController();
                doc.PrintController = pc;
                doc.DefaultPageSettings.Margins = new Margins(50, 50, 50, 50);
                doc.Print();
                PreviewPageInfo[] pages = pc.GetPreviewPageInfo();
                for (int i = 0; i < pages.Length; i++)
                {
                    Size s = pages[i].PhysicalSize;   // 1/100 inch
                    using (Bitmap bmp = new Bitmap(s.Width * 15 / 10, s.Height * 15 / 10))
                    using (Graphics gr = Graphics.FromImage(bmp))
                    {
                        gr.Clear(Color.White);
                        gr.DrawImage(pages[i].Image, 0, 0, bmp.Width, bmp.Height);
                        bmp.Save(prefix + "_page" + (i + 1) + ".png", ImageFormat.Png);
                    }
                }
                Console.WriteLine(prefix + ": " + pages.Length + " page(s)");
            }
            catch (Exception ex)
            {
                Console.WriteLine(prefix + ": printing not possible here: " + ex.Message);
            }
        }
    }
}
