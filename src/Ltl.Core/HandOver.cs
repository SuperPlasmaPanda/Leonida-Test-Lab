// One file handed to a page in this PC's own browser: the page asks this PC (127.0.0.1) for it, under an address nobody else
// can guess, and only pages of the site named get it. No other PC can reach it, and it stops once the file is fetched, or
// after some minutes.
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Ltl
{
    public static class HandOver
    {
        // The address the page can fetch the file from.
        public static string Offer(string file, string site, int minutes = 5)
        {
            var door = new TcpListener(IPAddress.Loopback, 0); door.Start(); var name = "/" + Guid.NewGuid().ToString("N"); int port = ((IPEndPoint)door.LocalEndpoint).Port; var until = DateTime.UtcNow.AddMinutes(minutes);
            // (the command line ends when its work is done: it waits for the page; a window goes on anyway, and may be closed)
            bool commandLine = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name == "ltl";
            new Thread(() =>
            {
                try
                {
                    bool given = false;
                    while (!given && DateTime.UtcNow < until)
                    {
                        if (!door.Pending()) { Thread.Sleep(20); continue; }
                        try { using (var c = door.AcceptTcpClient()) { c.ReceiveTimeout = 5000; c.SendTimeout = 60000; given = Answer(c.GetStream(), file, name, site); } } catch (IOException) { } catch (SocketException) { } catch (UnauthorizedAccessException) { }   // (the browser gave up: it may ask again)
                    }
                }
                finally { door.Stop(); }
            }) { IsBackground = !commandLine, Name = "a file for the browser" }.Start();
            return $"http://127.0.0.1:{port}{name}";
        }
        static bool Answer(Stream s, string file, string name, string site)
        {
            var head = new StringBuilder(); int b; while (head.Length < 16384 && !(head.Length >= 4 && head.ToString(head.Length - 4, 4) == "\r\n\r\n") && (b = s.ReadByte()) >= 0) head.Append((char)b);
            var ask = head.ToString().Split("\r\n"); var first = ask[0].Split(' '); string from = ask.FirstOrDefault(l => l.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase))?.Substring(7).Trim();
            void Say(string how, long length) { var h = Encoding.ASCII.GetBytes($"HTTP/1.1 {how}\r\nAccess-Control-Allow-Origin: {site}\r\nAccess-Control-Allow-Headers: *\r\nAccess-Control-Allow-Private-Network: true\r\nContent-Type: text/plain\r\nContent-Length: {length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"); s.Write(h, 0, h.Length); }
            if (first.Length < 2 || first[1] != name || from != null && from != site) { Say("404 Not Found", 0); return false; }
            if (first[0] == "OPTIONS") { Say("204 No Content", 0); return false; }   // (the browser asks first whether the page may)
            if (first[0] != "GET") { Say("405 Method Not Allowed", 0); return false; }
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { Say("200 OK", f.Length); f.CopyTo(s); } s.Flush(); return true;
        }
        public static void Check()
        {
            var file = Path.GetTempFileName(); const string site = "https://profiler.firefox.com";
            try
            {
                File.WriteAllText(file, "a recording"); var at = Offer(file, site, 1); using var web = new System.Net.Http.HttpClient();
                (int Code, string Text, string For) Get(string url, string from, string how = "GET") { var q = new System.Net.Http.HttpRequestMessage(new System.Net.Http.HttpMethod(how), url); if (from != null) q.Headers.Add("Origin", from); using var r = web.Send(q); using var t = new StreamReader(r.Content.ReadAsStream()); return ((int)r.StatusCode, t.ReadToEnd(), r.Headers.TryGetValues("Access-Control-Allow-Origin", out var o) ? o.First() : ""); }
                if (Get(at + "x", site).Code != 404) throw new Exception("another address was answered"); if (Get(at, "https://example.com").Text != "") throw new Exception("another site got the file");
                if (Get(at, site, "OPTIONS").Code != 204) throw new Exception("the browser's question was not answered"); var got = Get(at, site); if (got.Code != 200 || got.Text != "a recording" || got.For != site) throw new Exception($"got {got.Code} \"{got.Text}\" for {got.For}");
                Thread.Sleep(100); try { Get(at, site); throw new InvalidOperationException("still handed out after it was fetched"); } catch (System.Net.Http.HttpRequestException) { }
            }
            finally { File.Delete(file); }
        }
    }
}
