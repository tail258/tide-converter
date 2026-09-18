using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfSharp.Pdf.IO;

namespace Tide;

public static class SelfTest
{
    public static async Task<int> Run(string root)
    {
        Directory.CreateDirectory(root); var results = new List<object>();
        Settings.DirectoryPath = Path.Combine(root,"settings");
        var report = Path.Combine(root,"test-results.json");
        void Record(string test, bool passed, string detail = "") { results.Add(new { test, passed, detail }); File.WriteAllText(report,JsonSerializer.Serialize(results,Settings.Json)); if(!passed) throw new Exception(test + ": " + detail); }
        async Task<WorkerResult> Convert(string name, string[] inputs, ConvertOptions options)
        {
            if(options.OutputDirectory == new ConvertOptions().OutputDirectory) options.OutputDirectory = Path.Combine(root,"results");
            var result = await JobRunner.RunAsync(inputs,options,CancellationToken.None);
            Record(name,result.Success,result.Error); return result;
        }
        try
        {
            var input = Path.Combine(root,"inputs"); Directory.CreateDirectory(input);
            var visual = new DrawingVisual(); using(var dc = visual.RenderOpen()) { dc.DrawRectangle(Brushes.SteelBlue,null,new Rect(0,0,320,240)); dc.DrawEllipse(Brushes.Coral,null,new Point(160,120),60,60); }
            var bmp = new RenderTargetBitmap(640,480,192,192,PixelFormats.Pbgra32); bmp.Render(visual);
            var png = Path.Combine(input,"海岸 样本.png"); ConversionEngine.Encode(bmp,png,"png",100);
            var jpgResult = await Convert("PNG to JPEG",[png],new(){Mode=ConvertMode.Images,Format="jpg",Quality=92});
            var jpg = jpgResult.Files[0]; var decodedJpg=ConversionEngine.LoadImage(jpg);
            Record("JPEG dimensions preserved",decodedJpg.PixelWidth == 640 && decodedJpg.PixelHeight == 480);
            var pngResult = await Convert("JPEG to PNG",[jpg],new(){Mode=ConvertMode.Images,Format="png"});
            var decodedPng=ConversionEngine.LoadImage(pngResult.Files[0]);
            Record("JPEG to PNG preserves decoded pixels",SamePixels(decodedJpg,decodedPng));
            var transparent = Path.Combine(input,"透明图.png");
            var alpha = BitmapSource.Create(32,32,96,96,PixelFormats.Bgra32,null,new byte[32*32*4],32*4);
            ConversionEngine.Encode(alpha,transparent,"png",100);
            var alphaPng=await Convert("Transparent PNG preserved",[transparent],new(){Mode=ConvertMode.Images,Format="png"});
            Record("PNG alpha pixels unchanged",SamePixels(alpha,ConversionEngine.LoadImage(alphaPng.Files[0])));
            var alphaJpg=await Convert("Transparent PNG to white JPEG",[transparent],new(){Mode=ConvertMode.Images,Format="jpg",Quality=100});
            var white=new FormatConvertedBitmap(ConversionEngine.LoadImage(alphaJpg.Files[0]),PixelFormats.Bgra32,null,0); var whiteBytes=new byte[32*32*4]; white.CopyPixels(whiteBytes,128,0);
            Record("JPEG alpha becomes white",whiteBytes.Take(3).All(b=>b>=254));
            var low=await Convert("Low quality JPEG",[png],new(){Mode=ConvertMode.Images,Format="jpg",Quality=20});
            Record("Quality changes file size",new FileInfo(low.Files[0]).Length<new FileInfo(jpg).Length);
            byte[] hash = SHA256.HashData(File.ReadAllBytes(png));
            var copy1 = await Convert("Same folder name collision",[png],new(){Mode=ConvertMode.Images,Format="png",OutputDirectory=input});
            var copy2 = await Convert("Repeated output gets unique name",[png],new(){Mode=ConvertMode.Images,Format="png",OutputDirectory=input});
            Record("No overwrite",copy1.Files[0] != copy2.Files[0] && hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(png))));
            var merged = await Convert("PNG and JPEG merge to PDF",[png,jpg],new(){Mode=ConvertMode.ImagePdf,Format="pdf",Lossless=true,Paper="original"});
            using(var pdf=PdfReader.Open(merged.Files[0],PdfDocumentOpenMode.Import)) Record("Merged PDF has 2 pages",pdf.PageCount==2);
            var jpegPdf = await Convert("JPEG directly embedded",[jpg],new(){Mode=ConvertMode.ImagePdf,Format="pdf",Lossless=true});
            Record("Original JPEG stream retained",ContainsBytes(File.ReadAllBytes(jpegPdf.Files[0]),File.ReadAllBytes(jpg)));
            await Convert("Lossy A4 PDF",[png],new(){Mode=ConvertMode.ImagePdf,Format="pdf",Lossless=false,Quality=60,Paper="a4"});
            var pngPages = await Convert("PDF to PNG all pages",merged.Files.ToArray(),new(){Mode=ConvertMode.PdfImages,Format="png",Dpi=96});
            Record("All PDF pages exported",pngPages.Files.Count==2);
            var first=ConversionEngine.LoadImage(pngPages.Files[0]); Record("PDF respects source DPI and output DPI",first.PixelWidth == 320 && first.PixelHeight == 240,$"{first.PixelWidth}x{first.PixelHeight}");
            var jpgPages = await Convert("PDF to JPEG selected page",merged.Files.ToArray(),new(){Mode=ConvertMode.PdfImages,Format="jpg",Dpi=150,Pages="2",Quality=80});
            Record("Page selection",jpgPages.Files.Count==1 && Path.GetFileName(jpgPages.Files[0]).Contains("p002"));
            var selectedImage=ConversionEngine.LoadImage(jpgPages.Files[0]);
            Record("JPEG PDF output includes requested DPI",Math.Abs(selectedImage.DpiX-150)<0.1);
            var invalid=await JobRunner.RunAsync(merged.Files.ToArray(),new(){Mode=ConvertMode.PdfImages,Format="png",Pages="9",OutputDirectory=Path.Combine(root,"results")},CancellationToken.None);
            Record("Invalid page range fails cleanly",!invalid.Success && invalid.Error.Contains("范围"));
            var bad=Path.Combine(input,"损坏.pdf"); File.WriteAllText(bad,"not a pdf");
            var broken=await JobRunner.RunAsync([bad],new(){Mode=ConvertMode.PdfImages,Format="png",OutputDirectory=Path.Combine(root,"results")},CancellationToken.None);
            Record("Corrupt PDF fails cleanly",!broken.Success);
            Record("Page range parser deduplicates",ConversionEngine.ParsePages("1-2,2",2).SequenceEqual(new uint[]{0,1}));
            var cancelled=false; using(var cts=new CancellationTokenSource()){ cts.Cancel(); try{ await JobRunner.RunAsync([png],new(){Mode=ConvertMode.Images,Format="jpg"},cts.Token); } catch(OperationCanceledException){cancelled=true;} }
            Record("Cancellation honored",cancelled);
            bool stopped=false; var cancelledOutput=Path.Combine(root,"cancelled");
            using(var cts=new CancellationTokenSource(80)){try{await JobRunner.RunAsync([png],new(){Mode=ConvertMode.Images,Format="jpg",OutputDirectory=cancelledOutput},cts.Token);}catch(OperationCanceledException){stopped=true;}}
            Record("Active worker cancellation leaves no output",stopped && (!Directory.Exists(cancelledOutput)||!Directory.EnumerateFiles(cancelledOutput).Any()));
            // Word fixtures generated from RTF by LibreOffice avoid touching real user documents.
            var rtf=Path.Combine(input,"sample.rtf"); File.WriteAllText(rtf,"{\\rtf1\\ansi\\deff0 {\\fonttbl {\\f0 Arial;}}\\f0\\fs32 Tide conversion test\\par\\fs22 Paragraph one.\\par Table and layout check.\\par\\page Second page.}");
            var lo=ConversionEngine.LibreOfficePath();
            if(lo is not null)
            {
                var psi=new System.Diagnostics.ProcessStartInfo(lo){UseShellExecute=false,CreateNoWindow=true};
                foreach(var arg in new[]{"-env:UserInstallation="+new Uri(Path.Combine(root,"fixture-profile")).AbsoluteUri,"--headless","--convert-to","docx","--outdir",input,rtf}) psi.ArgumentList.Add(arg);
                using var process=System.Diagnostics.Process.Start(psi)!; await process.WaitForExitAsync();
                var docx=Path.Combine(input,"sample.docx"); Record("DOCX fixture generated",File.Exists(docx));
                foreach(string engine in ConversionEngine.HasWord ? new[]{"word","libreoffice"} : new[]{"libreoffice"})
                {
                    var doc=await Convert(engine+" DOCX to DOC",[docx],new(){Mode=ConvertMode.Documents,Format="doc",Engine=engine});
                    await Convert(engine+" DOC to DOCX",doc.Files.ToArray(),new(){Mode=ConvertMode.Documents,Format="docx",Engine=engine});
                    var docPdf=await Convert(engine+" DOCX to PDF",[docx],new(){Mode=ConvertMode.Documents,Format="pdf",Engine=engine});
                    using var pdf=PdfReader.Open(docPdf.Files[0],PdfDocumentOpenMode.Import); Record(engine+" Word pagination retained",pdf.PageCount==2);
                    await Convert(engine+" DOC to PDF",doc.Files.ToArray(),new(){Mode=ConvertMode.Documents,Format="pdf",Engine=engine});
                }
            }
            // Exercise the actual WPF queue and conversion handler, then capture its visual tree.
            var window=new MainWindow { ShowInTaskbar=false, ShowActivated=false, WindowStartupLocation=WindowStartupLocation.Manual, Left=-3000,Top=0 };
            window.Show(); await Task.Delay(250); window.SaveScreenshot(Path.Combine(root,"ui-documents.png"));
            window.NavImagePdf.IsChecked=true;
            window.AddFiles([png,jpg,png]); Record("UI rejects duplicate files",window.FileList.Items.Count==2);
            window.FileList.SelectedIndex=1; window.UpButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Record("UI merge ordering changes",((QueueItem)window.FileList.Items[0]).Path==jpg);
            window.DownButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            window.OutputBox.Text=Path.Combine(root,"ui-results");
            await window.ConvertQueueAsync();
            Record("UI conversion completes",window.StatusLabel.Text.Contains("已生成 1 个文件") && window.StartButton.IsEnabled);
            await Task.Delay(200); window.SaveScreenshot(Path.Combine(root,"ui-completed.png"));
            window.NavPdfImages.IsChecked=true; window.AddFiles(merged.Files); window.FormatBox.SelectedIndex=1;
            Record("UI quality control follows JPEG format",window.QualityPanel.Visibility==Visibility.Visible);
            window.SaveScreenshot(Path.Combine(root,"ui-pdf-images.png"));
            window.NavImages.IsChecked=true;
            var brokenPng=Path.Combine(input,"损坏.png");File.WriteAllText(brokenPng,"not an image");
            window.AddFiles([brokenPng,png]); await window.ConvertQueueAsync();
            Record("UI continues batch after failed input",((QueueItem)window.FileList.Items[0]).Status=="转换失败" && ((QueueItem)window.FileList.Items[1]).Status=="转换完成");
            window.Width=1080;window.Height=700;window.UpdateLayout();
            var buttonPosition=window.StartButton.TranslatePoint(new Point(0,0),(UIElement)window.Content);
            Record("Minimum window keeps start button visible",buttonPosition.Y+window.StartButton.ActualHeight<=((FrameworkElement)window.Content).ActualHeight);
            window.SaveScreenshot(Path.Combine(root,"ui-compact.png"));
            window.Close();
            File.WriteAllText(Path.Combine(root,"PASS.txt"),$"{results.Count} checks passed at {DateTime.Now:O}");
            return 0;
        }
        catch(Exception ex) { File.WriteAllText(Path.Combine(root,"FAIL.txt"),ex.ToString()); return 1; }
    }
    private static bool SamePixels(BitmapSource a,BitmapSource b)
    {
        if(a.PixelWidth!=b.PixelWidth||a.PixelHeight!=b.PixelHeight)return false;
        var aa=new FormatConvertedBitmap(a,PixelFormats.Bgra32,null,0);var bb=new FormatConvertedBitmap(b,PixelFormats.Bgra32,null,0);
        int stride=a.PixelWidth*4;var x=new byte[stride*a.PixelHeight];var y=new byte[x.Length];aa.CopyPixels(x,stride,0);bb.CopyPixels(y,stride,0);return x.SequenceEqual(y);
    }
    private static bool ContainsBytes(byte[] container,byte[] target) => container.AsSpan().IndexOf(target)>=0;
}
