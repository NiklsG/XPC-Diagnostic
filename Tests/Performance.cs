using System.Diagnostics;
partial class Dashboard
{
    internal static void MeasurePerformance()
    {
        Exception error = null;
        var thread = new Thread(() =>
        {
            var clock = Stopwatch.StartNew();
            var app = new System.Windows.Application();
            using var proc = Process.GetCurrentProcess();
            var w = new Dashboard(false);
            async Task Sample(string label)
            {
                var cpu = proc.TotalProcessorTime;
                var time = Stopwatch.StartNew();
                await Task.Delay(15000);
                proc.Refresh();
                Console.WriteLine($"{label} {proc.WorkingSet64/1048576d:F1} MiB CPU {(proc.TotalProcessorTime-cpu).TotalSeconds/time.Elapsed.TotalSeconds*100/Environment.ProcessorCount:F2}%");
            }
            w.ContentRendered += async (_,_) =>
            {
                try
                {
                    if (w.Tag != null) return;
                    w.Tag = true;
                    Console.WriteLine($"First frame {clock.ElapsedMilliseconds} ms");
                    await Task.Delay(6000);
                    w.expert=true; w.ShowPage(0);
                    await Sample("Overview");
                    w.ShowPage(2); await Sample("Monitoring");
                    var scan = await Scan.Start(1,30,false,"","",new Progress<(int,string)>(),false,false,w.service);
                    Console.WriteLine($"Full {scan.DurationSeconds:F2}s");
                    w.report=scan;
                    foreach(int route in new[]{0,2,20,3,25,19,32})
                    {
                        w.ShowPage(route);
                        await Task.Delay(480);
                        var root=(System.Windows.FrameworkElement)w.Content;
                        root.UpdateLayout();
                        var image=new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                        image.Render(root);
                        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
                        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                        using var dest=File.Create("Tests/obj/live-"+route+".png");encoder.Save(dest);
                    }
                }
                catch(Exception ex) {error = ex;}
                w.Close();
            };
            app.Run(w);
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if(error!=null) throw error;
    }
}
