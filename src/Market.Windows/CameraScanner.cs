using System.Diagnostics;
using System.Windows.Media.Imaging;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;
using ZXing;
using ZXing.Common;

namespace Market.Windows;

internal sealed partial class Register
{
    // Product forms take a single barcode. Checkout supplies an add callback
    // and keeps the scanner open until the cashier is finished.
    string? ScanCamera(Func<string,string>? accept=null,Func<string>? cartSummary=null,bool autoStartCamera=true)
    {
        bool continuous=accept!=null;
        string? barcode=null;
        var owner=Front;
        var cameras=Choice([],0);
        var status=Text(T("Finding cameras..."),14,Muted);
        var scanStatus=Text(T("Scan a barcode"),15,Ink,true);
        var summary=Text(cartSummary?.Invoke()??"",16,Green,true);
        var barcodeInput=Input();
        var preview=new Image{Stretch=Stretch.Uniform,Height=250};
        var view=new Border{Background=Brushes.Black,Child=preview,Visibility=Visibility.Collapsed};
        var dialog=new Window
        {
            Owner=owner,Title=T(continuous?"Barcode scanner":"Scan with camera"),Width=540,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,
            ResizeMode=ResizeMode.NoResize,Background=Surface,FlowDirection=FlowDirection
        };
        var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IReadOnlyList<DeviceInformation> devices=[];
        var start=new Button{Content=T("Start camera"),IsEnabled=false,Margin=new Thickness(4),
            MinHeight=36,Padding=new Thickness(14,6,14,6),Background=Green,Foreground=Brushes.White};
        var cancel=Btn(continuous?"Done scanning":"Close",dialog.Close,true);
        cancel.IsCancel=true;
        dialog.Content=new Border{Padding=new Thickness(16),Child=Stack(
            Text(T(continuous?"Barcode scanner":"Scan with camera"),22,Ink,true),
            Field("Barcode",barcodeInput),Text(T("USB / Bluetooth scanner (keyboard mode)"),12,Muted),
            scanStatus,summary,Field("Camera",cameras),view,status,Row(start,cancel))};
        dialog.Closed+=(_,_)=>closed.TrySetResult();
        bool accepting=false;
        void FocusScanner(){barcodeInput.Focus();barcodeInput.SelectAll();}
        void Receive(string value)
        {
            if(accepting||closed.Task.IsCompleted||string.IsNullOrWhiteSpace(value))return;
            accepting=true;
            try
            {
                value=value.Trim();
                if(!continuous){barcode=value;dialog.Close();return;}
                scanStatus.Text=accept!(value);
                scanStatus.Foreground=Green;
            }
            catch(SessionExpiredException){LoginPage();}
            catch(Exception ex)
            {
                scanStatus.Text=T(ex.Message);
                scanStatus.Foreground=Brushes.DarkRed;
            }
            finally
            {
                accepting=false;
                if(!closed.Task.IsCompleted)
                {
                    summary.Text=cartSummary?.Invoke()??"";
                    barcodeInput.Clear();
                    FocusScanner();
                }
            }
        }
        barcodeInput.PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.Enter&&(e.Key!=Key.Tab||string.IsNullOrWhiteSpace(barcodeInput.Text)))return;
            e.Handled=true;
            Receive(barcodeInput.Text);
        };
        dialog.PreviewTextInput+=(_,e)=>{
            if(barcodeInput.IsKeyboardFocusWithin||Keyboard.Modifiers.HasFlag(ModifierKeys.Control)||
                e.Text.Length==0||char.IsControl(e.Text[0]))return;
            FocusScanner();
            barcodeInput.SelectedText=e.Text;
            barcodeInput.CaretIndex=barcodeInput.Text.Length;
            e.Handled=true;
        };
        async Task ReadCamera(string deviceId)
        {
            using var capture=new MediaCapture();
            MediaFrameReader? reader=null;
            bool started=false;
            int processing=0;
            var decoder=new BarcodeReaderGeneric
            {
                AutoRotate=true,
                Options=new DecodingOptions{TryHarder=true}
            };
            long lastFrame=0;
            var gate=new CameraBarcodeGate();
            var failed=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            void FrameArrived(MediaFrameReader sender,MediaFrameArrivedEventArgs args)
            {
                if(closed.Task.IsCompleted||failed.Task.IsCompleted||Interlocked.Exchange(ref processing,1)!=0)return;
                bool dispatched=false;
                try
                {
                    long now=Stopwatch.GetTimestamp();
                    if(Stopwatch.GetElapsedTime(lastFrame,now).TotalMilliseconds<140)return;
                    lastFrame=now;
                    using var frame=sender.TryAcquireLatestFrame();
                    using var bitmap=frame?.VideoMediaFrame?.SoftwareBitmap;
                    if(bitmap==null)return;
                    using var converted=SoftwareBitmap.Convert(bitmap,BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore);
                    int width=converted.PixelWidth,height=converted.PixelHeight;
                    var data=new byte[checked(width*height*4)];
                    var buffer=new global::Windows.Storage.Streams.Buffer((uint)data.Length);
                    converted.CopyToBuffer(buffer);
                    using(var input=DataReader.FromBuffer(buffer))input.ReadBytes(data);
                    var image=BitmapSource.Create(width,height,96,96,PixelFormats.Bgr32,null,data,width*4);
                    image.Freeze();
                    var result=decoder.Decode(new RGBLuminanceSource(data,width,height,RGBLuminanceSource.BitmapFormat.BGRA32));
                    dialog.Dispatcher.BeginInvoke(new Action(()=>{
                        try
                        {
                            if(closed.Task.IsCompleted||failed.Task.IsCompleted)return;
                            preview.Source=image;
                            var code=result?.Text?.Trim();
                            if(gate.Observe(code,now))Receive(code!);
                        }
                        finally{Volatile.Write(ref processing,0);}
                    }));
                    dispatched=true;
                }
                catch(Exception ex){failed.TrySetResult(ex.Message);}
                finally{if(!dispatched)Volatile.Write(ref processing,0);}
            }
            void CaptureFailed(MediaCapture sender,MediaCaptureFailedEventArgs args)=>failed.TrySetResult(args.Message);
            capture.Failed+=CaptureFailed;
            try
            {
                await capture.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    VideoDeviceId=deviceId,StreamingCaptureMode=StreamingCaptureMode.Video,
                    MemoryPreference=MediaCaptureMemoryPreference.Cpu,
                    SharingMode=MediaCaptureSharingMode.SharedReadOnly
                });
                if(closed.Task.IsCompleted)return;
                var source=capture.FrameSources.Values
                    .Where(x=>x.Info.SourceKind==MediaFrameSourceKind.Color)
                    .OrderByDescending(x=>x.Info.MediaStreamType==MediaStreamType.VideoPreview).FirstOrDefault();
                if(source==null)throw new StoreError("No color camera is available.");
                reader=await capture.CreateFrameReaderAsync(source,MediaEncodingSubtypes.Bgra8);
                if(closed.Task.IsCompleted)return;
                reader.AcquisitionMode=MediaFrameReaderAcquisitionMode.Realtime;
                reader.FrameArrived+=FrameArrived;
                started=await reader.StartAsync()==MediaFrameReaderStartStatus.Success;
                if(!started)throw new StoreError("Could not start the camera.");
                status.Text=T(continuous?"Show each barcode. Move it away before scanning the same item again.":"Hold a barcode in front of the camera.");
                if(await Task.WhenAny(closed.Task,failed.Task)==failed.Task)
                    status.Text=T("Check camera access in Windows Settings.")+"\n"+await failed.Task;
            }
            catch(Exception ex)
            {
                if(!closed.Task.IsCompleted)status.Text=T("Check camera access in Windows Settings.")+"\n"+T(ex.Message);
            }
            finally
            {
                capture.Failed-=CaptureFailed;
                if(reader!=null)
                {
                    reader.FrameArrived-=FrameArrived;
                    try{if(started)await reader.StopAsync();}
                    catch(Exception){/* The device may have been unplugged. */}
                    finally{reader.Dispose();}
                }
            }
        }
        async Task Start()
        {
            if(cameras.SelectedIndex<0||closed.Task.IsCompleted)return;
            start.IsEnabled=false;cameras.IsEnabled=false;
            view.Visibility=Visibility.Visible;
            status.Text=T("Opening camera...");
            FocusScanner();
            await ReadCamera(devices[cameras.SelectedIndex].Id);
            if(!closed.Task.IsCompleted){start.IsEnabled=true;cameras.IsEnabled=true;}
        }
        start.Click+=async (_,_)=>await Start();
        dialog.ContentRendered+=async (_,_)=>{
            try
            {
                FocusScanner();
                devices=(await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture)).ToList();
                if(closed.Task.IsCompleted)return;
                cameras.ItemsSource=devices.Select(x=>x.Name).ToList();
                if(devices.Count==0){status.Text=T("No camera found. Connect a webcam and try again.");return;}
                cameras.SelectedIndex=0;
                start.IsEnabled=true;
                status.Text=T("Choose a camera and press Start camera.");
                if(autoStartCamera&&devices.Count==1)await Start();
            }
            catch(Exception ex){if(!closed.Task.IsCompleted)status.Text=T("Check camera access in Windows Settings.")+"\n"+T(ex.Message);}
        };
        dialog.ShowDialog();
        return barcode;
    }
}
