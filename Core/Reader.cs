// SPDX-License-Identifier: GPL-3.0-or-later
namespace PedalReTracker
{
    public static class Reader
    {
        /// <summary>Tells the format from the file's contents, not from its name.</summary>
        public static Module Read(byte[] b, Report rep) => ItReader.Is(b) ? ItReader.Read(b, rep) : XmReader.Is(b) ? XmReader.Read(b, rep) : S3mReader.Is(b) ? S3mReader.Read(b, rep) : ModReader.Read(b, rep);
    }
}
