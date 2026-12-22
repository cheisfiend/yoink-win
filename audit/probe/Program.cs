using System.Runtime.InteropServices; using System.Text; using Yoink.Core.Models; using Yoink.Core.Services;
Console.OutputEncoding = Encoding.UTF8;
if (args[0] == "downloads") {
  SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p);
  Console.WriteLine($"Windows says Downloads = {Marshal.PtrToStringUni(p)}"); Console.WriteLine($"Yoink uses             = {SettingsStore.GetDefaultDownloadsDirectory()}"); return;
}
if (args[0] == "locate") { Console.WriteLine(ToolLocator.LocateAll(args.Length > 1 ? args[1] : "")); return; }
if (args[0] == "meta") { var u = UrlClassifier.ExtractValidUrl(args[2])!; Console.WriteLine($"url passed: {u}");
  try { Console.WriteLine("title: " + (await YtDlpService.FetchMetadataAsync(u, new ToolPaths(args[1], null, null, null), false, "")).Title); } catch (Exception e) { Console.WriteLine("error: " + e.Message); } return; }
// dl <ytdlp> <ffmpeg> <outdir> <container> <url>
var tools = new ToolPaths(args[1], args[2] == "-" ? null : args[2], null, null);
var o = new DownloadOptions(VideoQuality.Best, Enum.Parse<VideoContainer>(args[4]), AudioFormat.M4a, args[3], true, true, false, false, "edge");
var done = new TaskCompletionSource(); string? file = null;
YtDlpService.StartDownload(args[5], o, tools, e => {
  if (e is DownloadEvent.OutputFile f) file = f.FilePath;
  if (e is DownloadEvent.Finished x) { Console.WriteLine($"  success={x.Success} error={x.ErrorMessage}"); done.TrySetResult(); } });
await Task.WhenAny(done.Task, Task.Delay(60000));
Console.WriteLine($"  reported path: {file}"); Console.WriteLine($"  File.Exists  : {File.Exists(file)}");
[DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr tok, out IntPtr path);
