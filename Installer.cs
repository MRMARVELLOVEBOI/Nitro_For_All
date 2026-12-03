using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NitroSenseInstaller
{
    public class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (!IsAdministrator())
            {
                ProcessStartInfo proc = new ProcessStartInfo();
                proc.UseShellExecute = true;
                proc.WorkingDirectory = Environment.CurrentDirectory;
                proc.FileName = Application.ExecutablePath;
                proc.Verb = "runas";
                try
                {
                    Process.Start(proc);
                }
                catch
                {
                    MessageBox.Show("Administrator privileges are required to install NitroSense drivers and services.",
                        "Elevation Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }

            Application.Run(new MainForm());
        }

        private static bool IsAdministrator()
        {
            WindowsIdentity identity = WindowsIdentity.GetCurrent();
            WindowsPrincipal principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public class SubStream : Stream
    {
        private readonly Stream _baseStream;
        private readonly long _offset;
        private readonly long _length;
        private long _position;

        public SubStream(Stream baseStream, long offset, long length)
        {
            _baseStream = baseStream;
            _offset = offset;
            _length = length;
            _position = 0;
            _baseStream.Seek(_offset, SeekOrigin.Begin);
        }

        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return true; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { return _length; } }

        public override long Position
        {
            get { return _position; }
            set { Seek(value, SeekOrigin.Begin); }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            long remaining = _length - _position;
            if (remaining <= 0) return 0;
            if (count > remaining) count = (int)remaining;

            _baseStream.Seek(_offset + _position, SeekOrigin.Begin);
            int read = _baseStream.Read(buffer, offset, count);
            _position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            long newPos = _position;
            if (origin == SeekOrigin.Begin) newPos = offset;
            else if (origin == SeekOrigin.Current) newPos += offset;
            else if (origin == SeekOrigin.End) newPos = _length + offset;

            if (newPos < 0) newPos = 0;
            if (newPos > _length) newPos = _length;
            _position = newPos;
            return _position;
        }

        public override void Flush() { }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
    }

    public class GpuInfo
    {
        public string Name;
        public string PciId;
        public bool IsNvidia;
    }

    public class MainForm : Form
    {
        private ProgressBar progressBar;
        private Label lblStatus;
        private Label lblHardware;
        private TextBox txtLog;
        private Button btnInstall;
        private Button btnLaunch;
        private Button btnUninstall;
        private CheckBox chkForceEmulation;

        private string pkgDir;
        private bool hasEmbeddedPayload = false;
        private long payloadOffset = 0;
        private long payloadLength = 0;
        private bool extractedToTemp = false;

        private string sysManufacturer = "Unknown";
        private string sysModel = "Generic PC";
        private string sysCpu = "Unknown CPU";
        private List<GpuInfo> detectedGpus = new List<GpuInfo>();

        public MainForm()
        {
            DetectSystemHardware();
            InitializeComponent();
            FindPackageDirectory();
            LogHardwareSummary();
        }

        private void DetectSystemHardware()
        {
            try
            {
                using (RegistryKey biosKey = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
                {
                    if (biosKey != null)
                    {
                        object mfg = biosKey.GetValue("SystemManufacturer");
                        object prod = biosKey.GetValue("SystemProductName");
                        if (mfg != null && !string.IsNullOrEmpty(mfg.ToString().Trim()))
                            sysManufacturer = mfg.ToString().Trim();
                        if (prod != null && !string.IsNullOrEmpty(prod.ToString().Trim()))
                            sysModel = prod.ToString().Trim();
                    }
                }
            }
            catch { }

            try
            {
                using (RegistryKey cpuKey = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (cpuKey != null)
                    {
                        object cpu = cpuKey.GetValue("ProcessorNameString");
                        if (cpu != null) sysCpu = cpu.ToString().Trim();
                    }
                }
            }
            catch { }

            try
            {
                string displayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
                using (RegistryKey classKey = Registry.LocalMachine.OpenSubKey(displayClass))
                {
                    if (classKey != null)
                    {
                        foreach (string subName in classKey.GetSubKeyNames())
                        {
                            if (subName.Equals("Properties", StringComparison.OrdinalIgnoreCase)) continue;
                            try
                            {
                                using (RegistryKey gpuKey = classKey.OpenSubKey(subName))
                                {
                                    if (gpuKey == null) continue;
                                    object descObj = gpuKey.GetValue("DriverDesc");
                                    object idObj = gpuKey.GetValue("MatchingDeviceId");
                                    if (descObj != null && idObj != null)
                                    {
                                        string desc = descObj.ToString().Trim();
                                        string rawId = idObj.ToString().Trim().ToUpperInvariant();
                                        int revIdx = rawId.IndexOf("&REV_", StringComparison.OrdinalIgnoreCase);
                                        string cleanId = revIdx > 0 ? rawId.Substring(0, revIdx) : rawId;

                                        if (cleanId.StartsWith("PCI\\"))
                                        {
                                            GpuInfo info = new GpuInfo();
                                            info.Name = desc;
                                            info.PciId = cleanId;
                                            info.IsNvidia = cleanId.Contains("VEN_10DE");
                                            detectedGpus.Add(info);
                                        }
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }
        }

        private void InitializeComponent()
        {
            this.Text = "Nitro For All — Universal NitroSense 5.2.84 Installer";
            this.Size = new Size(650, 560);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.BackColor = Color.FromArgb(22, 22, 26);
            this.ForeColor = Color.White;

            Label title = new Label();
            title.Text = "NITRO FOR ALL — NITROSENSE 5.2.84";
            title.Font = new Font("Segoe UI", 15.5f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(235, 60, 40);
            title.Location = new Point(20, 14);
            title.AutoSize = true;
            this.Controls.Add(title);

            Label subtitle = new Label();
            subtitle.Text = "Universal All-in-One Package for All Acer Models & Multi-Brand Windows PCs";
            subtitle.Font = new Font("Segoe UI", 9, FontStyle.Regular);
            subtitle.ForeColor = Color.FromArgb(180, 180, 185);
            subtitle.Location = new Point(22, 46);
            subtitle.AutoSize = true;
            this.Controls.Add(subtitle);

            Panel hwPanel = new Panel();
            hwPanel.Location = new Point(22, 72);
            hwPanel.Size = new Size(590, 62);
            hwPanel.BackColor = Color.FromArgb(32, 32, 38);
            hwPanel.BorderStyle = BorderStyle.FixedSingle;
            this.Controls.Add(hwPanel);

            string gpuSummary = detectedGpus.Count > 0 ? detectedGpus[detectedGpus.Count - 1].Name : "Standard Display Adapter";
            if (detectedGpus.Count > 1)
                gpuSummary = string.Format("{0} (+{1} more)", detectedGpus[detectedGpus.Count - 1].Name, detectedGpus.Count - 1);

            lblHardware = new Label();
            lblHardware.Text = string.Format("System: {0} — {1}\r\nCPU: {2}\r\nGPU: {3}", sysManufacturer, sysModel, sysCpu, gpuSummary);
            lblHardware.Font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            lblHardware.ForeColor = Color.FromArgb(215, 225, 235);
            lblHardware.Location = new Point(10, 6);
            lblHardware.Size = new Size(570, 50);
            hwPanel.Controls.Add(lblHardware);

            chkForceEmulation = new CheckBox();
            chkForceEmulation.Text = "Enable Universal Hardware Emulation (ACPI 165F + Dynamic Model Profile)";
            chkForceEmulation.Font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            chkForceEmulation.ForeColor = Color.FromArgb(200, 200, 205);
            chkForceEmulation.Location = new Point(22, 142);
            chkForceEmulation.AutoSize = true;
            chkForceEmulation.Checked = true;
            this.Controls.Add(chkForceEmulation);

            lblStatus = new Label();
            lblStatus.Text = "Ready to install. Click 'Install NitroSense' to begin.";
            lblStatus.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lblStatus.ForeColor = Color.FromArgb(225, 225, 225);
            lblStatus.Location = new Point(22, 170);
            lblStatus.AutoSize = true;
            this.Controls.Add(lblStatus);

            progressBar = new ProgressBar();
            progressBar.Location = new Point(22, 195);
            progressBar.Size = new Size(590, 22);
            progressBar.Minimum = 0;
            progressBar.Maximum = 100;
            progressBar.Value = 0;
            this.Controls.Add(progressBar);

            txtLog = new TextBox();
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.FromArgb(14, 14, 16);
            txtLog.ForeColor = Color.FromArgb(200, 205, 210);
            txtLog.Font = new Font("Consolas", 8.5f);
            txtLog.Location = new Point(22, 228);
            txtLog.Size = new Size(590, 225);
            this.Controls.Add(txtLog);

            btnInstall = new Button();
            btnInstall.Text = "Install NitroSense";
            btnInstall.Font = new Font("Segoe UI", 10, FontStyle.Bold);
            btnInstall.BackColor = Color.FromArgb(210, 45, 30);
            btnInstall.ForeColor = Color.White;
            btnInstall.FlatStyle = FlatStyle.Flat;
            btnInstall.FlatAppearance.BorderSize = 0;
            btnInstall.Location = new Point(22, 468);
            btnInstall.Size = new Size(165, 38);
            btnInstall.Click += BtnInstall_Click;
            this.Controls.Add(btnInstall);

            btnLaunch = new Button();
            btnLaunch.Text = "Launch NitroSense";
            btnLaunch.Font = new Font("Segoe UI", 10, FontStyle.Bold);
            btnLaunch.BackColor = Color.FromArgb(40, 140, 60);
            btnLaunch.ForeColor = Color.White;
            btnLaunch.FlatStyle = FlatStyle.Flat;
            btnLaunch.FlatAppearance.BorderSize = 0;
            btnLaunch.Location = new Point(198, 468);
            btnLaunch.Size = new Size(160, 38);
            btnLaunch.Enabled = false;
            btnLaunch.Click += (s, e) => LaunchNitroSense();
            this.Controls.Add(btnLaunch);

            btnUninstall = new Button();
            btnUninstall.Text = "Uninstall";
            btnUninstall.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            btnUninstall.BackColor = Color.FromArgb(75, 45, 45);
            btnUninstall.ForeColor = Color.White;
            btnUninstall.FlatStyle = FlatStyle.Flat;
            btnUninstall.FlatAppearance.BorderSize = 0;
            btnUninstall.Location = new Point(370, 468);
            btnUninstall.Size = new Size(120, 38);
            btnUninstall.Click += BtnUninstall_Click;
            this.Controls.Add(btnUninstall);

            Button btnExit = new Button();
            btnExit.Text = "Exit";
            btnExit.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            btnExit.BackColor = Color.FromArgb(45, 45, 50);
            btnExit.ForeColor = Color.White;
            btnExit.FlatStyle = FlatStyle.Flat;
            btnExit.FlatAppearance.BorderSize = 0;
            btnExit.Location = new Point(502, 468);
            btnExit.Size = new Size(110, 38);
            btnExit.Click += (s, e) => this.Close();
            this.Controls.Add(btnExit);
        }

        private void FindPackageDirectory()
        {
            string appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            if (Directory.Exists(Path.Combine(appDir, "NitroSense_Acer_5.2.84_W11x64")))
            {
                pkgDir = Path.Combine(appDir, "NitroSense_Acer_5.2.84_W11x64");
                Log("Using local package directory: " + pkgDir);
                return;
            }
            if (File.Exists(Path.Combine(appDir, "Setup\\NitroSenseConfig.msi")))
            {
                pkgDir = appDir;
                Log("Using current directory as package source.");
                return;
            }

            // Check for self-extracting embedded ZIP payload (footer: [8-byte offset][8-byte "NITROSFX"])
            try
            {
                string exePath = Application.ExecutablePath;
                using (FileStream fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length > 16)
                    {
                        fs.Seek(-16, SeekOrigin.End);
                        byte[] footer = new byte[16];
                        fs.Read(footer, 0, 16);
                        string magic = Encoding.ASCII.GetString(footer, 8, 8);
                        if (magic == "NITROSFX")
                        {
                            payloadOffset = BitConverter.ToInt64(footer, 0);
                            payloadLength = (fs.Length - 16) - payloadOffset;
                            if (payloadOffset > 0 && payloadLength > 0)
                            {
                                hasEmbeddedPayload = true;
                                pkgDir = Path.Combine(Path.GetTempPath(), "Nitro_For_All_5.2.84");
                                Log("Standalone SFX mode active (embedded payload: " + (payloadLength / (1024 * 1024)) + " MB).");
                                return;
                            }
                        }
                    }
                }
            }
            catch { }

            pkgDir = @"D:\Love Boi\Program\Nitro\NitroSense_Acer_5.2.84_W11x64";
            Log("Fallback package directory: " + pkgDir);
        }

        private void ExtractEmbeddedPayload()
        {
            if (!hasEmbeddedPayload) return;
            if (File.Exists(Path.Combine(pkgDir, "Setup\\NitroSenseConfig.msi")))
            {
                Log("Using cached extracted files in temp folder.");
                return;
            }

            Log("Extracting embedded NitroSense package to: " + pkgDir);
            if (!Directory.Exists(pkgDir)) Directory.CreateDirectory(pkgDir);

            using (FileStream fs = new FileStream(Application.ExecutablePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (SubStream sub = new SubStream(fs, payloadOffset, payloadLength))
            using (ZipArchive archive = new ZipArchive(sub, ZipArchiveMode.Read))
            {
                int total = archive.Entries.Count;
                int count = 0;
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    count++;
                    string fullPath = Path.GetFullPath(Path.Combine(pkgDir, entry.FullName));
                    if (!fullPath.StartsWith(Path.GetFullPath(pkgDir), StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(fullPath);
                    }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                        entry.ExtractToFile(fullPath, true);
                    }

                    if (count % 25 == 0 || count == total)
                    {
                        int pct = 5 + (int)((count / (double)total) * 20.0);
                        UpdateProgress(pct, string.Format("Extracting package ({0}/{1})...", count, total));
                    }
                }
            }
            extractedToTemp = true;
            Log("Extraction complete.");
        }

        private void LogHardwareSummary()
        {
            Log(string.Format("Detected Brand: {0} | Model: {1}", sysManufacturer, sysModel));
            bool isAcer = sysManufacturer.IndexOf("Acer", StringComparison.OrdinalIgnoreCase) >= 0;
            Log(isAcer
                ? "Acer hardware detected. Universal bypass & profile generator ready."
                : "Non-Acer brand detected (" + sysManufacturer + "). Universal emulation mode enabled.");
            foreach (GpuInfo gpu in detectedGpus)
                Log("Detected GPU: " + gpu.Name + " [" + gpu.PciId + "]");
        }

        private void Log(string message)
        {
            if (this.InvokeRequired)
            {
                this.Invoke(new Action<string>(Log), message);
                return;
            }
            txtLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine);
        }

        private void UpdateProgress(int value, string status)
        {
            if (this.InvokeRequired)
            {
                this.Invoke(new Action<int, string>(UpdateProgress), value, status);
                return;
            }
            progressBar.Value = Math.Min(100, Math.Max(0, value));
            lblStatus.Text = status;
        }

        private void SetButtonsEnabled(bool enabled)
        {
            if (this.InvokeRequired)
            {
                this.Invoke(new Action<bool>(SetButtonsEnabled), enabled);
                return;
            }
            btnInstall.Enabled = enabled;
            btnUninstall.Enabled = enabled;
        }

        private void BtnInstall_Click(object sender, EventArgs e)
        {
            SetButtonsEnabled(false);
            bool emulate = chkForceEmulation.Checked;
            Thread t = new Thread(() => DoInstallation(emulate));
            t.IsBackground = true;
            t.Start();
        }

        private void BtnUninstall_Click(object sender, EventArgs e)
        {
            if (MessageBox.Show("Are you sure you want to uninstall NitroSense 5.2.84 and its services?",
                "Confirm Uninstall", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            SetButtonsEnabled(false);
            Thread t = new Thread(DoUninstallation);
            t.IsBackground = true;
            t.Start();
        }

        private void StopAllSenseProcesses()
        {
            string[] procs = { "NitroSense", "AcerCentralService", "AcerAgentService", "AcerHardwareService",
                               "AcerLightingService", "AcerService", "AcerServiceWrapper", "AcerSysMonitorService",
                               "AcerSystemCentralService", "AcerSysHardwareService", "AcerDIAgent", "AcerCCAgent",
                               "AcerQAAgent", "SenseOverlay" };
            foreach (string p in procs)
            {
                try { foreach (Process proc in Process.GetProcessesByName(p)) proc.Kill(); } catch { }
            }
        }

        private void DoInstallation(bool emulateHardware)
        {
            try
            {
                UpdateProgress(3, "Stopping conflicting services...");
                Log("Stopping active NitroSense and telemetry processes...");
                StopAllSenseProcesses();

                if (hasEmbeddedPayload)
                {
                    UpdateProgress(5, "Extracting embedded NitroSense package...");
                    ExtractEmbeddedPayload();
                }

                UpdateProgress(28, "Applying universal model verification bypass...");
                Log("Configuring universal bypass flags in registry (skipCheck=1, devMode=1)...");
                ApplyRegistryBypass();

                UpdateProgress(35, "Generating dynamic hardware & model profiles...");
                Log("Creating dynamic .ini and Settings.json for: " + sysModel);
                WriteDynamicProfiles();

                UpdateProgress(42, "Installing base configuration...");
                Log("Installing NitroSenseConfig.msi...");
                RunProcess("msiexec.exe", string.Format("/i \"{0}\\Setup\\NitroSenseConfig.msi\" /qn /norestart", pkgDir));

                UpdateProgress(52, "Installing driver prerequisites...");
                string devconFlag = emulateHardware ? "1" : "0";
                Log("Installing Prerequisites.msi (DEVCON=" + devconFlag + ")...");
                RunProcess("msiexec.exe", string.Format("/i \"{0}\\Setup\\Prerequisites.msi\" SETUPBASEROOT=\"{0}\" DEVCON=\"{1}\" ARM=\"0\" /qn /norestart", pkgDir, devconFlag));

                UpdateProgress(65, "Configuring Diagnostic & Battery Agent services...");
                Log("Deploying AcerDIAgent, AcerCCAgent & AcerQAAgent...");
                DeployAgentServices();

                if (emulateHardware)
                {
                    UpdateProgress(74, "Binding virtual ACPI device nodes and drivers...");
                    Log("Registering ACPI 165F device nodes with devcon & pnputil...");
                    BindDrivers();
                }

                UpdateProgress(85, "Registering NitroSense UWP Application...");
                Log("Provisioning and registering UWP package...");
                RegisterUwp();

                UpdateProgress(93, "Enabling Loopback and refreshing telemetry...");
                Log("Enabling CheckNetIsolation loopback exemption...");
                RunProcess("CheckNetIsolation.exe", "LoopbackExempt -a -n=\"ULICTekInc.NitroSenseforNotebook_nt9dgb7efx6bt\"");
                Log("Resetting performance counters (lodctr /R)...");
                RunProcess("lodctr.exe", "/R");

                Log("Starting Acer services...");
                StartAcerServices();

                if (extractedToTemp && Directory.Exists(pkgDir))
                {
                    UpdateProgress(98, "Cleaning up temporary extraction files...");
                    try { Directory.Delete(pkgDir, true); } catch { }
                }

                UpdateProgress(100, "Installation Complete!");
                Log(">>> NitroSense 5.2.84 successfully installed for " + sysManufacturer + " " + sysModel + "! <<<");

                this.Invoke(new Action(() =>
                {
                    btnLaunch.Enabled = true;
                    btnInstall.Text = "Re-Install";
                    SetButtonsEnabled(true);
                }));
            }
            catch (Exception ex)
            {
                Log("ERROR: " + ex.Message);
                UpdateProgress(0, "Installation encountered an error.");
                SetButtonsEnabled(true);
            }
        }

        private void DoUninstallation()
        {
            try
            {
                UpdateProgress(15, "Stopping NitroSense services...");
                Log("Stopping running processes and services...");
                StopAllSenseProcesses();

                string[] srvs = { "AcerDIAgentSvis", "AcerCCAgentSvis", "AcerQAAgentSvis", "AASSvc",
                                  "AcerLightingService", "AcerService", "AcerSystemMonitorService" };
                foreach (string s in srvs)
                {
                    RunProcess("sc.exe", "stop " + s);
                    RunProcess("sc.exe", "delete " + s);
                }

                UpdateProgress(45, "Removing UWP application...");
                Log("Removing NitroSense UWP package...");
                RunProcess("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"Get-AppxPackage -Name '*NitroSense*' | Remove-AppxPackage -ErrorAction SilentlyContinue; Get-AppxProvisionedPackage -Online | Where-Object { $_.DisplayName -match 'NitroSense' } | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue\"");

                UpdateProgress(75, "Uninstalling MSI packages...");
                Log("Removing NitroSenseConfig.msi and Prerequisites.msi...");
                RunProcess("msiexec.exe", "/x {97769754-A97D-49D3-A351-B138F3C94265} /qn /norestart");
                RunProcess("msiexec.exe", "/x {FDB6E19C-3097-4455-B6E5-021E056856E5} /qn /norestart");

                UpdateProgress(100, "Uninstallation Complete!");
                Log(">>> NitroSense 5.2.84 has been uninstalled. <<<");
                this.Invoke(new Action(() =>
                {
                    btnLaunch.Enabled = false;
                    SetButtonsEnabled(true);
                }));
            }
            catch (Exception ex)
            {
                Log("Uninstall Error: " + ex.Message);
                SetButtonsEnabled(true);
            }
        }

        private void ApplyRegistryBypass()
        {
            string[] subKeys = { @"SOFTWARE\Acer\XSense", @"SOFTWARE\WOW6432Node\Acer\XSense" };
            foreach (string sub in subKeys)
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.CreateSubKey(sub))
                    {
                        if (k != null)
                        {
                            k.SetValue("skipCheck", "1", RegistryValueKind.String);
                            k.SetValue("devMode", "1", RegistryValueKind.String);
                            k.DeleteValue("FAKE_MODEL", false);
                        }
                    }
                }
                catch { }

                try
                {
                    using (RegistryKey k = Registry.LocalMachine.CreateSubKey(sub))
                    {
                        if (k != null)
                        {
                            k.SetValue("skipCheck", "1", RegistryValueKind.String);
                            k.SetValue("devMode", "1", RegistryValueKind.String);
                            k.DeleteValue("FAKE_MODEL", false);
                        }
                    }
                }
                catch { }
            }
        }

        private string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name;
        }

        private void WriteDynamicProfiles()
        {
            string safeModel = SanitizeFileName(sysModel);

            List<GpuInfo> profileGpus = new List<GpuInfo>();
            foreach (GpuInfo g in detectedGpus)
            {
                if (g.IsNvidia) profileGpus.Add(g);
            }
            if (profileGpus.Count == 0 && detectedGpus.Count > 0)
            {
                profileGpus.AddRange(detectedGpus);
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("[OC_CPU]");
            sb.AppendLine("Count=0");
            sb.AppendLine("[PL_CPU]");
            sb.AppendLine("BIOSVersion=000");
            sb.AppendLine("[OC_GPU]");
            sb.AppendLine("Count=" + profileGpus.Count);
            for (int i = 0; i < profileGpus.Count; i++)
            {
                sb.AppendLine(string.Format("GPUName{0}={1}", i + 1, profileGpus[i].PciId));
            }
            sb.AppendLine();
            foreach (GpuInfo g in profileGpus)
            {
                sb.AppendLine("[" + g.PciId + "]");
                sb.AppendLine("Quiet=0");
                sb.AppendLine("Default=0");
                sb.AppendLine("Performance=100");
                sb.AppendLine("RAM_Quiet=0");
                sb.AppendLine("RAM_Default=0");
                sb.AppendLine("RAM_Performance=200");
            }

            string iniContent = sb.ToString();
            string path1 = Path.Combine(pkgDir, @"AgentService\driver\x64\" + safeModel + ".ini");
            try { File.WriteAllText(path1, iniContent); } catch { }

            string oemAgentDir = @"C:\ProgramData\OEM\AcerAgentService";
            try
            {
                if (!Directory.Exists(oemAgentDir)) Directory.CreateDirectory(oemAgentDir);
                File.WriteAllText(Path.Combine(oemAgentDir, safeModel + ".ini"), iniContent);
            }
            catch { }

            string modelsDir = @"C:\ProgramData\OEM\NitroSense\Models";
            try
            {
                if (!Directory.Exists(modelsDir)) Directory.CreateDirectory(modelsDir);
                string modelJsonPath = Path.Combine(modelsDir, safeModel + ".json");
                if (!File.Exists(modelJsonPath))
                {
                    string defaultJson = "{\r\n" +
                        "    \"PreloadList\": [\r\n" +
                        "        \"CareCenter.exe\",\r\n" +
                        "        \"NVIDIA GeForce Experience.exe\",\r\n" +
                        "        \"NVIDIA app.exe\"\r\n" +
                        "    ],\r\n" +
                        "    \"ACDCModeSet\": true,\r\n" +
                        "    \"ModeSwitchKey\": true,\r\n" +
                        "    \"DisplayPort\": \"full\",\r\n" +
                        "    \"Lighting\": {\r\n" +
                        "        \"keyboard\": true,\r\n" +
                        "        \"lightbar\": false,\r\n" +
                        "        \"logo\": false,\r\n" +
                        "        \"lightbar_rear\": false\r\n" +
                        "    },\r\n" +
                        "    \"boot_animation_sound\": false,\r\n" +
                        "    \"windowsMenuKey\": false,\r\n" +
                        "    \"TrueHarmony\": true\r\n" +
                        "}";
                    File.WriteAllText(modelJsonPath, defaultJson);
                }
            }
            catch { }
        }

        private void DeployAgentServices()
        {
            string sys32 = Environment.GetFolderPath(Environment.SpecialFolder.System);

            // AcerDIAgent handles battery diagnostics and runs cleanly across all brands
            DeploySingleAgent("AcerDIAgent", "AcerDIAgent.exe", "AcerDIAgentSvis", "Acer Device Information Agent", sys32);

            // AcerCCAgent and AcerQAAgent probe Acer-specific SMBIOS/WMI tables and can crash (0xc0000005) on non-Acer PCs
            bool isAcer = sysManufacturer.IndexOf("Acer", StringComparison.OrdinalIgnoreCase) >= 0;
            if (isAcer)
            {
                DeploySingleAgent("AcerCCAgent", "AcerCCAgent.exe", "AcerCCAgentSvis", "Acer Care Center Service", sys32);
                DeploySingleAgent("AcerQAAgent", "AcerQAAgent.exe", "AcerQAAgentSvis", "Acer Quick Access Service", sys32);
            }
            else
            {
                Log("Non-Acer system detected: skipping AcerCCAgent/AcerQAAgent to prevent WMI crash.");
                RunProcess("sc.exe", "stop AcerCCAgentSvis");
                RunProcess("sc.exe", "delete AcerCCAgentSvis");
                RunProcess("sc.exe", "stop AcerQAAgentSvis");
                RunProcess("sc.exe", "delete AcerQAAgentSvis");
            }
        }

        private void DeploySingleAgent(string folderName, string exeName, string serviceName, string displayName, string sys32)
        {
            string srcDir = Path.Combine(pkgDir, folderName);
            if (!Directory.Exists(srcDir)) return;

            try
            {
                string srcExe = Path.Combine(srcDir, exeName);
                string dstExe = Path.Combine(sys32, exeName);
                if (File.Exists(srcExe)) File.Copy(srcExe, dstExe, true);

                string subDir = Path.Combine(sys32, folderName);
                if (!Directory.Exists(subDir)) Directory.CreateDirectory(subDir);
                foreach (string f in Directory.GetFiles(srcDir))
                    File.Copy(f, Path.Combine(subDir, Path.GetFileName(f)), true);

                RunProcess("sc.exe", string.Format("create {0} binPath= \"{1}\" start= auto DisplayName= \"{2}\"", serviceName, dstExe, displayName));
                RunProcess("sc.exe", "start " + serviceName);
            }
            catch (Exception e) { Log(folderName + " notice: " + e.Message); }
        }

        private void BindDrivers()
        {
            string devcon = Path.Combine(pkgDir, @"AcerService\devcon.exe");
            if (File.Exists(devcon))
            {
                RunProcess(devcon, string.Format("install \"{0}\\AgentService\\driver\\PredatorServiceExtension.inf\" \"ACPI\\VEN_1025&DEV_165F&SUBSYS_10021025\"", pkgDir));
                RunProcess(devcon, string.Format("install \"{0}\\AgentService\\driver\\PredatorService.inf\" \"SWC\\SWComp_AcerNBAgentServiceDriver\"", pkgDir));
                RunProcess(devcon, string.Format("install \"{0}\\AcerService\\driver\\ext\\AcerServiceExtension.inf\" \"ACPI\\VEN_1025&DEV_165F&SUBSYS_10021025\"", pkgDir));
                RunProcess(devcon, string.Format("install \"{0}\\AcerService\\driver\\swc\\AcerServiceComponent.inf\" \"SWC\\SWComp_AcerServiceComponent\"", pkgDir));
                RunProcess(devcon, string.Format("install \"{0}\\AcerSystemMonitorService\\SysMonitorServiceExtension.inf\" \"ACPI\\VEN_1025&DEV_165F&SUBSYS_10011025\"", pkgDir));
                RunProcess(devcon, string.Format("install \"{0}\\AcerSystemMonitorService\\SysMonitorService.inf\" \"SWC\\VEN_1025&DEV_165F&SWComp_AcerSysMonitorServiceDriver\"", pkgDir));
            }

            foreach (string inf in Directory.GetFiles(pkgDir, "*.inf", SearchOption.AllDirectories))
            {
                if (inf.IndexOf("\\ARM\\", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    RunProcess("pnputil.exe", string.Format("/add-driver \"{0}\" /install", inf));
                }
            }
            RunProcess("pnputil.exe", "/scan-devices");
        }

        private void RegisterUwp()
        {
            string uwpDir = Path.Combine(pkgDir, "UWP");
            string appx = Path.Combine(uwpDir, "92086ed242014d8fadab04e6217e62b4.appx");
            string xaml = Path.Combine(uwpDir, "Microsoft.UI.Xaml.2.8_8.2501.31001.0_x64__8wekyb3d8bbwe.appx");
            string vc1 = Path.Combine(uwpDir, "Microsoft.VCLibs.140.00.UWPDesktop_14.0.33728.0_x64__8wekyb3d8bbwe.appx");
            string vc2 = Path.Combine(uwpDir, "Microsoft.VCLibs.140.00_14.0.33519.0_x64__8wekyb3d8bbwe.appx");
            string lic = Path.Combine(uwpDir, "92086ed242014d8fadab04e6217e62b4_License1.xml");

            RunProcess("dism.exe", string.Format("/Online /Add-ProvisionedAppxPackage /PackagePath:\"{0}\" /DependencyPackagePath:\"{1}\",\"{2}\",\"{3}\" /LicensePath:\"{4}\"",
                appx, xaml, vc1, vc2, lic));

            string psCmd = string.Format("Add-AppxPackage -Path '{0}' -DependencyPath @('{1}', '{2}', '{3}')",
                appx, xaml, vc1, vc2);
            RunProcess("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + psCmd + "\"");
        }

        private void StartAcerServices()
        {
            string[] srvs = { "AcerDIAgentSvis", "AcerCCAgentSvis", "AcerQAAgentSvis", "AASSvc",
                              "AcerLightingService", "AcerService", "AcerSystemMonitorService" };
            foreach (string s in srvs)
            {
                RunProcess("sc.exe", "config " + s + " start= auto");
                RunProcess("sc.exe", "start " + s);
            }
        }

        private void LaunchNitroSense()
        {
            try
            {
                string launcher = @"C:\Program Files\NitroSense\Prerequisites\NitroSenseLauncher.exe";
                if (File.Exists(launcher))
                    Process.Start(launcher);
                else
                    Process.Start("explorer.exe", "shell:AppsFolder\\ULICTekInc.NitroSenseforNotebook_nt9dgb7efx6bt!App");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not launch NitroSense: " + ex.Message, "Launch Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RunProcess(string filename, string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = filename;
                psi.Arguments = args;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(60000);
                }
            }
            catch (Exception ex)
            {
                Log("Warning (" + filename + "): " + ex.Message);
            }
        }
    }
}
