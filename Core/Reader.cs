// SPDX-License-Identifier: GPL-3.0-or-later
namespace PedalReTracker
{
    public static class Reader
    {
        /// <summary>Tells the format from the file's contents, not from its name.</summary>
        public static Module Read(byte[] b, Report rep) => PolyReader.Is(b) ? PolyReader.Read(b, rep) : MedReader.Is(b) ? MedReader.Read(b, rep) : MedReader.Old(b) ? throw new ModuleException("A song from MED 1 or 2, before the MMD formats. Load it in OctaMED and save it as a module.") : ItReader.Is(b) ? ItReader.Read(b, rep) : XmReader.Is(b) ? XmReader.Read(b, rep) : S3mReader.Is(b) ? S3mReader.Read(b, rep) : ModReader.Read(b, rep);
    }
}
