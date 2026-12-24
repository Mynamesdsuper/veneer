namespace Veneer.Core.Tests;

public class LogTests
{
    [Fact]
    public void A_line_written_while_another_process_holds_the_log_is_not_lost()
    {
        // The update helper and the Veneer it starts (or Veneer and its watchdog) append to the same file at once.
        Directory.CreateDirectory(AppPaths.Logs);
        string line = "log test " + Guid.NewGuid().ToString("N");
        using (Hold())
        {
            Log.Write(line);
            Thread.Sleep(150); // the background writer tries now, and finds the file busy
        }

        Log.Flush();
        using var reader = new StreamReader(new FileStream(Log.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        Assert.Contains(line, reader.ReadToEnd());

        // The other tests write to the same log in the background: wait for a moment when nobody does.
        static FileStream Hold()
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    return new FileStream(Log.FilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException) when (attempt < 100)
                {
                    Thread.Sleep(10);
                }
            }
        }
    }
}
