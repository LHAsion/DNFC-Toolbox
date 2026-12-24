using System;
using System.IO;

namespace Dnfclf
{
    public static class DataPaths
    {
        public static string ResolveDataDirectory()
        {
            string overridePath = Environment.GetEnvironmentVariable("DNFCLF_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(overridePath))
                return Path.GetFullPath(overridePath);
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DNFCLF");
        }
    }
}
