namespace Veneer.Core.Tests;

public class LogTests
{
    [Fact]
    public void A_line_written_while_another_process_holds_the_log_is_not_lost()
    {
        // The update helper and the Veneer it starts (or Veneer and its watchdog) append to the same file at once.
        Directory.CreateDirectory(AppPaths.Logs);
        string line = "log test " + Guid.NewGuid().ToString("N");
        using (new FileStream(Log.FilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Log.Write(line);
            Thread.Sleep(150); // the background writer tries now, and finds the file busy
        }

        Log.Flush();
        Assert.Contains(line, File.ReadAllText(Log.FilePath));
    }
}
