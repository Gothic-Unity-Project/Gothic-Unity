using System.Collections.Generic;
using System.Linq;
using Gothic.Core.Domain.SaveGames;
using NUnit.Framework;
using ZenKit;

namespace Gothic.Tests.EditMode.SaveGames
{
    /// <summary>
    /// SAVEDAT.SAV is a line based ASCII archive. Log texts with line breaks (The Chronicles of Myrtana 2.0, a Gothic 2
    /// mod: recipe lists) made ZenKit fail to read the save.
    /// </summary>
    public class SaveDatTextCodecTest
    {
        private const string _header = "ZenGin Archive\nver 1\nzCArchiverGeneric\nASCII\nsaveGame 1\ndate \nuser x\n" +
                                       "END\nobjects 0          \nEND\n\n";


        [TestCase("Szczur na patyku: \n- Laga, \n- Torebka pieprzu")]
        [TestCase("Windows\r\nline")]
        [TestCase(@"C:\new \\ \n literal")]
        [TestCase("ends with a line break\n")]
        [TestCase("")]
        public void EncodeDecodeRoundTrip(string text)
        {
            var encoded = SaveDatTextCodec.Encode(text);

            Assert.IsFalse(encoded.Contains('\n') || encoded.Contains('\r'));
            Assert.AreEqual(text, SaveDatTextCodec.Decode(encoded));
        }

        [Test]
        public void DecodeKeepsOtherBackslashes()
        {
            Assert.AreEqual(@"C:\Gothic\system", SaveDatTextCodec.Decode(@"C:\Gothic\system"));
        }

        [Test]
        public void TryEncodeIsFalseWithoutLineBreaks()
        {
            var topics = new List<SaveLogTopic> { Topic("Gotowanie", "Szczur na patyku") };

            Assert.IsFalse(SaveDatTextCodec.TryEncode(topics, out _));
        }

        [Test]
        public void TryEncodeAndDecodeLogTopics()
        {
            var topics = new List<SaveLogTopic> { Topic("Gotowanie", "first", "Szczur:\n- Laga,\n- Sól") };

            Assert.IsTrue(SaveDatTextCodec.TryEncode(topics, out var encoded));
            Assert.AreEqual(@"Szczur:\n- Laga,\n- Sól", encoded[0].Entries[1]);
            Assert.AreEqual("first", encoded[0].Entries[0]);

            Assert.IsTrue(SaveDatTextCodec.TryDecode(encoded, out var decoded));
            Assert.AreEqual(topics[0].Entries, decoded[0].Entries);
            Assert.AreEqual(topics[0].Description, decoded[0].Description);
        }

        [Test]
        public void RepairJoinsRawLineBreaksIntoTheirString()
        {
            // As an older build wrote it: the entry's line breaks are raw, a byte of the code page (0xF3 'ó') stays.
            var broken = Bytes(_header +
                               "LOGTOPICENTRYCOUNT=int:1\n" +
                               "ENTRYDESCRIPTION=string:Szczur na patyku: \n- Laga, \n- S\u00f3l\\x\n" +
                               "[% % 0 0]\n" +
                               "[]\n" +
                               "numSymbols=int:1\n");

            Assert.IsTrue(SaveDatTextCodec.TryRepair(broken, out var repaired, out var lineBreaks));
            Assert.AreEqual(2, lineBreaks);
            Assert.AreEqual(Bytes(_header +
                                  "LOGTOPICENTRYCOUNT=int:1\n" +
                                  "ENTRYDESCRIPTION=string:Szczur na patyku: \\n- Laga, \\n- S\u00f3l\\\\x\n" +
                                  "[% % 0 0]\n" +
                                  "[]\n" +
                                  "numSymbols=int:1\n"), repaired);

            // A repaired (or new) file has nothing to repair.
            Assert.IsFalse(SaveDatTextCodec.TryRepair(repaired, out _, out _));
        }

        [Test]
        public void RepairKeepsAnEmptyLineOfAText()
        {
            var broken = Bytes(_header + "\tENTRYDESCRIPTION=string:a\n\nb\n\tLOGTOPICENTRYCOUNT=int:1\n");

            Assert.IsTrue(SaveDatTextCodec.TryRepair(broken, out var repaired, out _));
            Assert.AreEqual(Bytes(_header + "\tENTRYDESCRIPTION=string:a\\n\\nb\n\tLOGTOPICENTRYCOUNT=int:1\n"),
                repaired);
        }

        [Test]
        public void RepairRefusesAnUnknownLine()
        {
            // Not after a string entry: not ours to guess.
            var broken = Bytes(_header + "day=int:0\n- Laga, \n");

            Assert.IsFalse(SaveDatTextCodec.TryRepair(broken, out _, out _));
        }

        private static SaveLogTopic Topic(string description, params string[] entries)
        {
            return new SaveLogTopic
            {
                Description = description,
                Section = SaveTopicSection.Notes,
                Status = SaveTopicStatus.Free,
                Entries = entries.ToList()
            };
        }

        /// <summary>
        /// One byte per char like a single byte code page (cp1250 and alike).
        /// </summary>
        private static byte[] Bytes(string text)
        {
            return text.Select(c => (byte)c).ToArray();
        }
    }
}
