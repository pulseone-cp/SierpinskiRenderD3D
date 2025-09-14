using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Diagnostics;
using SierpinskiRender.Rendering;

namespace SierpinskiRender
{
    public partial class Form1 : Form
    {
        private volatile bool _running = false;
        private CancellationTokenSource _cts;
        private Task _renderTask;
        private Bitmap _bitmap;
        private byte[] _pixelData;
        private int _width;
        private int _height;
        private int _stride;
        private readonly object _sync = new object();

        private readonly Random _rand = new Random();
        private float _zoomFactor = 1.0f;

        // New 3D vector canvas mode
        private bool _useVector3D = true;
        private PersistentVector3DCanvas _canvas3D;
        private VectorScene3D _scene3D;
        private Vector3 _v1m, _v2m, _v3m; // model-space triangle
        private Vector3 _current3D;

        // step/trace controls
        private long _stepDelayNs = 0;
        private bool _showTraces = false;

        // overlay trace data
        private bool _overlayVisible = false;
        private bool _traceHasData = false;
        private bool _overlayOneShotPending = false;
        private PointF _traceFrom, _traceTo, _traceMid;

        // Triangle vertices and current point (in pixel space)
        private PointF _v1, _v2, _v3;
        private PointF _current;

        public Form1()
        {
            InitializeComponent();
            // Ensure minimum size as requested
            this.MinimumSize = new Size(600, 600);
            // Initialize UI defaults
            if (trackZoom != null)
            {
                trackZoom.Value = 100; // 100%
                lblZoom.Text = $"Zoom: {trackZoom.Value}%";
            }
            if (numDelay != null)
            {
                // Interpret UI delay as seconds; convert to nanoseconds
                _stepDelayNs = (long)(numDelay.Value * 1_000_000_000m);
            }
            if (chkShowTraces != null)
            {
                _showTraces = chkShowTraces.Checked;
            }
            // Prepare initial canvas
            InitCanvas();
        }


        private void InitCanvas()
        {
            if (_useVector3D)
            {
                // Create vector scene and canvas lazily
                if (_scene3D == null)
                {
                    _scene3D = new VectorScene3D();
                }
                if (_canvas3D == null)
                {
                    // Prefer DirectX stub to signal DX capability; it inherits the software renderer behavior
                    _canvas3D = new DirectXRendererStub
                    {
                        Dock = DockStyle.Fill,
                        BackColor = Color.White,
                        Scene = _scene3D
                    };
                    _canvas3D.Zoom = Math.Max(0.1f, trackZoom?.Value / 100f ?? 1.0f);
                    // hook draw callback to allow UI updates during rendering
                    _canvas3D.DrawCompleted += Canvas3DOnDrawCompleted;
                    // place the canvas where the picture box is
                    _canvas3D.Location = pictureBoxCanvas.Location;
                    _canvas3D.Size = pictureBoxCanvas.Size;
                    this.Controls.Add(_canvas3D);
                    _canvas3D.BringToFront();
                }

                // Hide the old picture-based canvas
                if (pictureBoxCanvas != null)
                {
                    pictureBoxCanvas.Visible = false;
                }

                // Initialize model-space equilateral triangle (centered near origin on Z=0 plane)
                ComputeTriangleVerticesModel();
                _current3D = new Vector3((_v1m.X + _v2m.X + _v3m.X) / 3f, (_v1m.Y + _v2m.Y + _v3m.Y) / 3f, 0f);
                // Warm-up toward attractor without drawing
                for (int i = 0; i < 100; i++)
                {
                    NextChaosStep3D(draw: false);
                }
                // Seed scene with triangle vertices so something is visible immediately
                _scene3D?.AddPoint(_v1m);
                _scene3D?.AddPoint(_v2m);
                _scene3D?.AddPoint(_v3m);
                _scene3D?.Commit();
                _canvas3D?.InvalidateScene();
                return;
            }

            if (pictureBoxCanvas == null)
                return;

            var size = pictureBoxCanvas.ClientSize;
            if (size.Width <= 0 || size.Height <= 0)
                return;

            StopRendering(); // Ensure not drawing while we rebuild

            lock (_sync)
            {
                _width = Math.Max(1, size.Width);
                _height = Math.Max(1, size.Height);
                _stride = _width * 4; // 32bpp, 4 bytes per pixel

                _pixelData = new byte[_stride * _height];
                // Fill white background
                for (int i = 0; i < _pixelData.Length; i += 4)
                {
                    _pixelData[i + 0] = 255; // B
                    _pixelData[i + 1] = 255; // G
                    _pixelData[i + 2] = 255; // R
                    _pixelData[i + 3] = 255; // A
                }

                _bitmap?.Dispose();
                _bitmap = new Bitmap(_width, _height, PixelFormat.Format32bppArgb);
                UpdateBitmapFromBuffer();
                // Wir zeichnen künftig im Paint-Handler selbst, um Lock-Konflikte zu vermeiden
                pictureBoxCanvas.Image = null;

                // reset any overlay trace
                _overlayVisible = false;
                _traceHasData = false;

                ComputeTriangleVertices();
                // Initialize current point at centroid
                _current = new PointF((_v1.X + _v2.X + _v3.X) / 3f, (_v1.Y + _v2.Y + _v3.Y) / 3f);
                // Run a few warm-up iterations without drawing to move into attractor
                for (int i = 0; i < 100; i++)
                {
                    NextChaosStep(draw: false);
                }
            }
        }

        private void ComputeTriangleVertices()
        {
            float w = _width;
            float h = _height;
            float min = Math.Min(w, h);
            // Apply zoom so that higher zoom values make the triangle larger (not smaller)
            float side = (min - 20f) * Math.Max(0.1f, _zoomFactor);
            float hTri = (float)(Math.Sqrt(3) / 2.0 * side);
            float cx = w / 2f;
            float cy = h / 2f;

            _v1 = new PointF(cx, cy - hTri / 2f);           // top
            _v2 = new PointF(cx - side / 2f, cy + hTri / 2f); // bottom-left
            _v3 = new PointF(cx + side / 2f, cy + hTri / 2f); // bottom-right
        }

        private void ComputeTriangleVerticesModel()
        {
            // Unit-sized equilateral triangle in model space (Z=0 plane), centered on origin.
            float side = 1.6f; // a bit less than viewport to have margins
            float hTri = (float)(Math.Sqrt(3) / 2.0 * side);
            _v1m = new Vector3(0f, hTri / 2f, 0f);
            _v2m = new Vector3(-side / 2f, -hTri / 2f, 0f);
            _v3m = new Vector3(side / 2f, -hTri / 2f, 0f);
        }

        private void NextChaosStep3D(bool draw)
        {
            // Choose one of the three vertices randomly in model space
            int r = _rand.Next(3);
            Vector3 target = r == 0 ? _v1m : (r == 1 ? _v2m : _v3m);
            // midpoint between current and target
            _current3D = Vector3.Lerp(_current3D, target, 0.5f);
            if (draw)
            {
                _scene3D?.AddPoint(_current3D);
            }
        }

        private void StartRendering()
        {
            if (_running)
                return;

            _running = true;
            btnStartStop.Text = "Stop";
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _renderTask = Task.Run(() => RenderLoop(token), token);
        }

        private void StopRendering()
        {
            if (!_running)
                return;

            try
            {
                _cts?.Cancel();
                _renderTask?.Wait(200);
            }
            catch { /* ignore */ }
            finally
            {
                _running = false;
                btnStartStop.Text = "Start";
                _cts?.Dispose();
                _cts = null;
                _renderTask = null;
            }
        }

        private void RenderLoop(CancellationToken token)
        {
            const int batchSize = 50000; // number of points per update
            try
            {
                while (!token.IsCancellationRequested)
                {
                    bool stepMode = _stepDelayNs > 0 || _showTraces;
                    if (_useVector3D)
                    {
                        if (stepMode)
                        {
                            lock (_sync)
                            {
                                NextChaosStep3D(draw: true);
                                _scene3D?.Commit();
                            }
                            if (_canvas3D != null && _canvas3D.IsHandleCreated)
                            {
                                try { _canvas3D.BeginInvoke((Action)(() => _canvas3D.InvalidateScene())); } catch { }
                            }
                            long ns = _stepDelayNs;
                            if (ns > 0) { DelayNanoseconds(ns); }
                        }
                        else
                        {
                            lock (_sync)
                            {
                                for (int i = 0; i < batchSize; i++)
                                {
                                    NextChaosStep3D(draw: true);
                                }
                                _scene3D?.Commit();
                            }
                            if (_canvas3D != null && _canvas3D.IsHandleCreated)
                            {
                                try { _canvas3D.BeginInvoke((Action)(() => _canvas3D.InvalidateScene())); } catch { }
                            }
                            Thread.Sleep(10);
                        }
                    }
                    else
                    {
                        if (stepMode)
                        {
                            StepInfo info;
                            lock (_sync)
                            {
                                info = NextChaosStepWithInfo(draw: true);
                                UpdateBitmapFromBuffer();
                                if (_showTraces)
                                {
                                    _traceFrom = info.From;
                                    _traceTo = info.Target;
                                    _traceMid = info.Mid;
                                    _traceHasData = true;
                                    _overlayVisible = true;
                                    _overlayOneShotPending = true;
                                }
                            }
                            if (pictureBoxCanvas.IsHandleCreated)
                            {
                                try { pictureBoxCanvas.BeginInvoke((Action)(() => pictureBoxCanvas.Invalidate())); } catch { }
                            }
                            long ns = _stepDelayNs;
                            if (ns > 0)
                            {
                                DelayNanoseconds(ns);
                            }
                            // Do not clear overlay here; let the Paint handler show it for one frame and hide it afterward.
                        }
                        else
                        {
                            lock (_sync)
                            {
                                for (int i = 0; i < batchSize; i++)
                                {
                                    NextChaosStep(draw: true);
                                }
                                UpdateBitmapFromBuffer();
                            }
                            if (pictureBoxCanvas.IsHandleCreated)
                            {
                                try { pictureBoxCanvas.BeginInvoke((Action)(() => pictureBoxCanvas.Invalidate())); } catch { }
                            }
                            // Slight pause to keep UI responsive
                            Thread.Sleep(10);
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch { /* ignore */ }
        }

        private static void DelayNanoseconds(long nanoseconds)
        {
            if (nanoseconds <= 0) return;
            // Sleep for whole milliseconds if large enough
            if (nanoseconds >= 1_000_000)
            {
                int ms = (int)Math.Min(int.MaxValue, nanoseconds / 1_000_000);
                if (ms > 0)
                {
                    Thread.Sleep(ms);
                    nanoseconds -= ms * 1_000_000L;
                }
            }
            if (nanoseconds <= 0) return;
            long ticksRequired = (long)(nanoseconds * (double)Stopwatch.Frequency / 1_000_000_000.0);
            if (ticksRequired <= 0) return;
            long start = Stopwatch.GetTimestamp();
            while (Stopwatch.GetTimestamp() - start < ticksRequired)
            {
                Thread.SpinWait(50);
            }
        }

        private struct StepInfo
        {
            public PointF From;
            public PointF Target;
            public PointF Mid;
        }

        private StepInfo NextChaosStepWithInfo(bool draw)
        {
            PointF from = _current;
            // Choose one of the three vertices randomly
            int r = _rand.Next(3);
            PointF target = r == 0 ? _v1 : (r == 1 ? _v2 : _v3);
            PointF mid = new PointF((from.X + target.X) / 2f, (from.Y + target.Y) / 2f);
            _current = mid;

            if (draw)
            {
                int x = (int)mid.X;
                int y = (int)mid.Y;
                if ((uint)x < (uint)_width && (uint)y < (uint)_height)
                {
                    int idx = y * _stride + x * 4;
                    // Black pixel, full alpha (BGRA)
                    _pixelData[idx + 0] = 0;   // B
                    _pixelData[idx + 1] = 0;   // G
                    _pixelData[idx + 2] = 0;   // R
                    _pixelData[idx + 3] = 255; // A
                }
            }
            return new StepInfo { From = from, Target = target, Mid = mid };
        }

        private void NextChaosStep(bool draw)
        {
            // Choose one of the three vertices randomly
            int r = _rand.Next(3);
            PointF target = r == 0 ? _v1 : (r == 1 ? _v2 : _v3);
            _current = new PointF((_current.X + target.X) / 2f, (_current.Y + target.Y) / 2f);

            if (draw)
            {
                int x = (int)_current.X;
                int y = (int)_current.Y;
                if ((uint)x < (uint)_width && (uint)y < (uint)_height)
                {
                    int idx = y * _stride + x * 4;
                    // Black pixel, full alpha (BGRA)
                    _pixelData[idx + 0] = 0;   // B
                    _pixelData[idx + 1] = 0;   // G
                    _pixelData[idx + 2] = 0;   // R
                    _pixelData[idx + 3] = 255; // A
                }
            }
        }

        private void UpdateBitmapFromBuffer()
        {
            if (_bitmap == null || _pixelData == null) return;
            var rect = new Rectangle(0, 0, _width, _height);
            BitmapData data = _bitmap.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                // In 32bppArgb, stride should be width*4. If not, copy row by row
                if (data.Stride == _stride)
                {
                    Marshal.Copy(_pixelData, 0, data.Scan0, _pixelData.Length);
                }
                else
                {
                    int copyWidth = Math.Min(_stride, Math.Abs(data.Stride));
                    int rows = _height;
                    IntPtr dest = data.Scan0;
                    int srcOffset = 0;
                    for (int y = 0; y < rows; y++)
                    {
                        Marshal.Copy(_pixelData, srcOffset, dest, copyWidth);
                        dest = IntPtr.Add(dest, data.Stride);
                        srcOffset += _stride;
                    }
                }
            }
            finally
            {
                _bitmap.UnlockBits(data);
            }
        }

        private RectangleF GetImageDisplayRectangle()
        {
            var pbRect = pictureBoxCanvas?.ClientRectangle ?? Rectangle.Empty;
            if (_width <= 0 || _height <= 0 || pbRect.Width <= 0 || pbRect.Height <= 0)
                return RectangleF.Empty;
            float imgW = _width, imgH = _height;
            float pbW = pbRect.Width, pbH = pbRect.Height;
            float scale = Math.Min(pbW / imgW, pbH / imgH);
            float dstW = imgW * scale;
            float dstH = imgH * scale;
            float x = pbRect.Left + (pbW - dstW) / 2f;
            float y = pbRect.Top + (pbH - dstH) / 2f;
            return new RectangleF(x, y, dstW, dstH);
        }

        private void pictureBoxCanvas_Paint(object sender, PaintEventArgs e)
        {
            // Owner-draw with defensive guards: if GDI+ complains about locked bitmap, skip this frame.
            lock (_sync)
            {
                try
                {
                    if (_bitmap == null || _width <= 0 || _height <= 0)
                        return;

                    var rect = GetImageDisplayRectangle();
                    if (rect.Width <= 0 || rect.Height <= 0) return;

                    var g = e.Graphics;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;

                    // Draw image
                    g.DrawImage(_bitmap, rect);

                    // Optional overlay
                    if (_overlayVisible && _showTraces && _traceHasData)
                    {
                        float sx = rect.Width / _width;
                        float sy = rect.Height / _height;
                        Func<PointF, PointF> map = p => new PointF(rect.Left + p.X * sx, rect.Top + p.Y * sy);
                        var pFrom = map(_traceFrom);
                        var pTo = map(_traceTo);
                        var pMid = map(_traceMid);

                        using (var pen = new Pen(Color.Lime, 2f))
                        {
                            g.DrawLine(pen, pFrom, pTo);
                        }
                        using (var brushT = new SolidBrush(Color.Red))
                        {
                            float r = 4f;
                            g.FillEllipse(brushT, pTo.X - r, pTo.Y - r, r * 2, r * 2);
                        }
                        using (var brushM = new SolidBrush(Color.Black))
                        {
                            float r2 = 3f;
                            g.FillEllipse(brushM, pMid.X - r2, pMid.Y - r2, r2 * 2, r2 * 2);
                        }

                        // One-shot: after drawing, hide the overlay so it displays for exactly one paint
                        if (_overlayOneShotPending)
                        {
                            _overlayOneShotPending = false;
                            _overlayVisible = false;
                        }
                    }
                }
                catch (InvalidOperationException)
                {
                    // Ignore transient GDI+ state (e.g., bitmap momentarily locked). Next repaint will succeed.
                }
                catch
                {
                    // Swallow any unexpected paint-time GDI+ errors to keep UI stable.
                }
            }
        }

        private void Canvas3DOnDrawCompleted(object sender, DrawCompletedEventArgs e)
        {
            // Pump UI messages after each draw to keep the UI responsive during continuous rendering
            try { Application.DoEvents(); } catch { }
        }

        private void chkShowTraces_CheckedChanged(object sender, EventArgs e)
        {
            _showTraces = chkShowTraces.Checked;
        }

        private void numDelay_ValueChanged(object sender, EventArgs e)
        {
            // Treat the numeric as seconds; convert to nanoseconds for the delay helper
            _stepDelayNs = (long)(numDelay.Value * 1_000_000_000m);
        }

        private void btnStartStop_Click(object sender, EventArgs e)
        {
            if (_running) StopRendering(); else StartRendering();
        }

        private void btnExport_Click(object sender, EventArgs e)
        {
            using (var sfd = new SaveFileDialog())
            {
                sfd.Title = "Export Image";
                sfd.Filter = "PNG Image (*.png)|*.png|JPEG Image (*.jpg)|*.jpg|Bitmap Image (*.bmp)|*.bmp";
                sfd.AddExtension = true;
                sfd.FileName = "sierpinski";
                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    if (_useVector3D)
                    {
                        // Render current canvas to bitmap without recomputing scene
                        if (_canvas3D == null) return;
                        using (var bmp = new Bitmap(_canvas3D.Width, _canvas3D.Height))
                        {
                            _canvas3D.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                            var ext = System.IO.Path.GetExtension(sfd.FileName)?.ToLowerInvariant();
                            ImageFormat fmt = ImageFormat.Png;
                            if (ext == ".jpg" || ext == ".jpeg") fmt = ImageFormat.Jpeg;
                            else if (ext == ".bmp") fmt = ImageFormat.Bmp;
                            bmp.Save(sfd.FileName, fmt);
                        }
                    }
                    else
                    {
                        lock (_sync)
                        {
                            if (_bitmap == null) return;
                            // Clone to avoid locking issues
                            using (var clone = new Bitmap(_bitmap))
                            {
                                var ext = System.IO.Path.GetExtension(sfd.FileName)?.ToLowerInvariant();
                                ImageFormat fmt = ImageFormat.Png;
                                if (ext == ".jpg" || ext == ".jpeg") fmt = ImageFormat.Jpeg;
                                else if (ext == ".bmp") fmt = ImageFormat.Bmp;
                                clone.Save(sfd.FileName, fmt);
                            }
                        }
                    }
                }
            }
        }

        private void trackZoom_ValueChanged(object sender, EventArgs e)
        {
            _zoomFactor = Math.Max(0.1f, trackZoom.Value / 100f);
            lblZoom.Text = $"Zoom: {trackZoom.Value}%";
            if (_useVector3D)
            {
                if (_canvas3D != null)
                {
                    _canvas3D.Zoom = _zoomFactor;
                    _canvas3D.InvalidateView();
                }
            }
            else
            {
                // Recompute vertices and clear image (legacy path)
                bool wasRunning = _running;
                InitCanvas();
                if (wasRunning) StartRendering();
            }
        }

        private void pictureBoxCanvas_SizeChanged(object sender, EventArgs e)
        {
            if (_useVector3D)
            {
                // Do not regenerate scene; only update view
                _canvas3D?.InvalidateView();
                return;
            }
            // Legacy path: Re-create the image on resize
            bool wasRunning = _running;
            InitCanvas();
            if (wasRunning) StartRendering();
        }

        private void Form1_FormClosing(object sender, FormClosingEventArgs e)
        {
            StopRendering();
            lock (_sync)
            {
                _bitmap?.Dispose();
                _bitmap = null;
            }
        }
    }
}