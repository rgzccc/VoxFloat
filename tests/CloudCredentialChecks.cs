using VoxFloat.Audio.Cloud;

internal static class CloudCredentialChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("Cloud credentials: " + message);
    }

    internal static void Run()
    {
        var sample = new string('x', 20);
        Check(CloudCredentials.IsValid(sample) && CloudCredentials.IsValid(new string('~', 1024))
            && CloudCredentials.IsValid("fake-key.test_01." + sample), "printable ASCII and both limits");
        Check(!CloudCredentials.IsValid("") && !CloudCredentials.IsValid(sample[1..])
            && !CloudCredentials.IsValid(new string('x', 1025)), "out of range");
        foreach (var c in " \t\r\n\0\u001f\u007f\u00a0密")
            Check(!CloudCredentials.IsValid(sample + c + sample), "invalid key character");
        Console.WriteLine("PASS: cloud API key validation");
    }

    // Opt-in only. Never reuse a configured provider's target.
    internal static void RoundTrip()
    {
        string id = "test-" + Guid.NewGuid().ToString("N");
        string first = "fake-key." + Guid.NewGuid().ToString("N");
        string second = ("fake-replacement." + Guid.NewGuid().ToString("N")).PadRight(1024, 'x');
        Check(!CloudCredentials.Exists(id) && CloudCredentials.Read(id) == "", "unused test target");
        try
        {
            CloudCredentials.Save(id, first);
            Check(CloudCredentials.Exists(id) && CloudCredentials.Read(id) == first, "save and read");
            Check(!CloudCredentials.Exists(id + "-other"), "provider isolation");
            foreach (var invalid in new[] { id.ToUpperInvariant(), id + "/other", id + "\0suffix" })
            {
                try { CloudCredentials.Exists(invalid); throw new Exception("Invalid provider accepted"); }
                catch (ArgumentException) { }
            }
            try
            {
                CloudCredentials.Save(id, first + "\n");
                throw new Exception("Invalid key accepted");
            }
            catch (ArgumentException ex) { Check(!ex.ToString().Contains(first), "redacted validation error"); }
            Check(CloudCredentials.Read(id) == first, "invalid replacement preserves the original");
            CloudCredentials.Save(id, second);
            Check(CloudCredentials.Read(id) == second, "replace with maximum length");
        }
        finally { CloudCredentials.Delete(id); }
        Check(!CloudCredentials.Exists(id) && CloudCredentials.Read(id) == "", "delete");
        CloudCredentials.Delete(id);
        Console.WriteLine("PASS: isolated Windows cloud credential round trip and cleanup");
    }
}
