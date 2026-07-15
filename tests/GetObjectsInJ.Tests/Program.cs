using System.Text;
using GetObjectsInJ;

TestRawCodeScanning();
TestIniParsing();
TestExtractionAndCsv();
Console.WriteLine("All tests passed.");

static void TestRawCodeScanning()
{
    var jass = """
        globals
            integer a = 'A001'
            integer b = 'B002'
            integer c = 'hdhw'
            integer duplicate = 'A001'
            string ignored = "text 'FAKE' and escaped \"'NOPE'\""
            // integer comment = 'C003'
            /* 'D004' */
            integer invalid = 'abc-'
            integer validDigits = '1234'
        endglobals
        """;
    var ids = ObjectDataExtractor.FindReferencedIds(jass);
    Equal(["A001", "B002", "hdhw", "1234"], ids, "四字碼掃描、去重或註解/字串排除錯誤");
}

static void TestIniParsing()
{
    var ini = """
        [A001]
        Name = "火焰,衝擊" ; 註解

        [B002]
        Name = [[多行
        名稱;不是註解]]

        [C003]
        Name = [=[含有 ]] 符號
        與 # 字元]=] # 關閉後的內容忽略

        [D004]
        name='簡短名稱'
        """;
    var names = ObjectDataExtractor.ReadIniNames(ini);
    Assert(names["A001"] == "火焰,衝擊", "雙引號 Name 解析錯誤");
    Assert(names["B002"] == "多行\n名稱;不是註解", "Lua [[...]] 長字串解析錯誤");
    Assert(names["C003"] == "含有 ]] 符號\n與 # 字元", "Lua [=[...]=] 長字串解析錯誤");
    Assert(names["D004"] == "簡短名稱", "單引號或不分大小寫的 Name 解析錯誤");

    var buffIni = """
        [B001]
        EditorName = "編輯器名稱"
        Bufftip = [=[增幅長字串名稱]=]

        [B002]
        _parent = "B002"
        """;
    var buffNames = ObjectDataExtractor.ReadIniNames(buffIni, ObjectKind.Buff);
    Assert(buffNames["B001"] == "增幅長字串名稱", "Buff 應優先使用 Bufftip 名稱");
    Assert(buffNames.ContainsKey("B002") && buffNames["B002"] == string.Empty,
        "沒有顯示名稱的 Buff section 仍必須視為已匹配");
}

static void TestExtractionAndCsv()
{
    var root = Path.Combine(Path.GetTempPath(), $"GetObjectsInJ-{Guid.NewGuid():N}");
    Directory.CreateDirectory(root);
    try
    {
        var j = Path.Combine(root, "anything.txt");
        File.WriteAllText(j, "set a='A001'\nset b='B002'\nset c='BUFF'\nset e='BNAM'\nset f='MISS'\nset d='DUPE'", Encoding.UTF8);
        var sources = new List<ObjectSource>();
        foreach (var kind in Enum.GetValues<ObjectKind>())
        {
            var path = Path.Combine(root, $"custom-{kind}.data");
            var content = kind switch
            {
                ObjectKind.Ability => "[A001]\nName=技能一\n[DUPE]\nName=重複技能",
                ObjectKind.Buff => "[BUFF]\n_parent=BUFF\n[BNAM]\nBufftip=[=[增幅名稱]=]",
                ObjectKind.Unit => "[B002]\nName=部隊二\n[DUPE]\nName=重複部隊",
                _ => string.Empty
            };
            File.WriteAllText(path, content, Encoding.UTF8);
            sources.Add(new ObjectSource(kind, path));
        }

        var selected = new HashSet<ObjectKind> { ObjectKind.Ability, ObjectKind.Buff, ObjectKind.Unit };
        var result = ObjectDataExtractor.Extract(j, sources, selected);
        Assert(result.MatchedRows.Count == 6, "多類型分類或同 ID 跨 INI 處理錯誤");
        Assert(result.MatchedRows.Any(row => row.Id == "BUFF" && row.Type == "增幅" && row.Name == string.Empty),
            "無名稱 Buff section 被誤判成未匹配");
        Assert(result.MatchedRows.Any(row => row.Id == "BNAM" && row.Name == "增幅名稱"),
            "Bufftip 未作為 Buff 顯示名稱");
        Equal(["MISS"], result.UnmatchedIds, "未匹配 ID 判斷錯誤");

        var csv = Path.Combine(root, "out.csv");
        ObjectDataExtractor.WriteCsv(csv, result.MatchedRows, result.UnmatchedIds);
        var bytes = File.ReadAllBytes(csv);
        Assert(bytes is [0xEF, 0xBB, 0xBF, ..], "CSV 必須是 UTF-8 BOM");
        var text = File.ReadAllText(csv);
        Assert(!text.Contains("ID,名稱,類型"), "CSV 不應包含標題列");
        Assert(text.Contains("A001,技能一,技能"), "CSV 欄位順序應為 ID、名稱、類型");
        Assert(text.Contains("MISS,,未匹配"), "未匹配資料的 CSV 欄位順序錯誤");
    }
    finally
    {
        Directory.Delete(root, true);
    }
}

static void Equal(IEnumerable<string> expected, IEnumerable<string> actual, string message) =>
    Assert(expected.SequenceEqual(actual), message + $"；實際：{string.Join(", ", actual)}");

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
