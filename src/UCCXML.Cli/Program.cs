using NPOI.SS.UserModel;
using Npoi.Mapper;
using UCCXML.Core;
using System.Net;
using System.Text;

string detailsPath = Path.GetDirectoryName(Environment.ProcessPath) ??
  throw new Exception($"No details.json file found in {Environment.ProcessPath}.");
Console.WriteLine($"Looking for details.json in {detailsPath}");
Details details = Details.BuildDetails(Path.Combine(detailsPath, "details.json"));
bool verboseMode = details.Verbose ?? false;
string outputPath = Path.Combine(
    details.OutputPath ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
    "Output"
   );
Directory.CreateDirectory(outputPath);
(string ApiKey, string SosKey) = Details.GetKeys();
CalicoApi calicoApi = new(ApiKey, SosKey);

void EndProgram(string? endMessage = null)
{
  Console.WriteLine(endMessage ?? $"Done! Documents should be saved at {outputPath}/Documents");
  Console.WriteLine("Press ENTER to close...");
  Console.ReadLine();
  Environment.Exit(0);
}

static List<Debtor> ReadDebtors(string pathToFile)
{
  IWorkbook workbook;
  using FileStream file = new(pathToFile, FileMode.Open, FileAccess.Read);
  workbook = WorkbookFactory.Create(file);
  var mapper = new Mapper(workbook);
  var items = mapper.Take<Debtor>("sheet0");
  List<Debtor> debtors = [];
  foreach (var item in items)
  {
    var debtor = item.Value;
    if (debtor is not null && debtor.DealName is not null) debtors.Add(debtor);
  }
  return debtors;
}

async Task HandleReceiptInputAsync(string path, string outDirectory)
{
  Console.WriteLine("Receipt list detected.");
  List<Debtor.Receipt> receipts = [];
  PrintIfVerbose("Getting receipts...");
  using StreamReader file = new(path);
  string? headerLine = await file.ReadLineAsync();
  string? line;
  while ((line = await file.ReadLineAsync()) is not null)
  {
    string[] lineItems = line.Split(",");
    string dealName = lineItems[0];
    string receiptId = lineItems[1];
    if (receiptId != "NORECEIPT") receipts.Add(new(dealName, receiptId));
    else Console.WriteLine($"Deal: {dealName} has no receipt.");
  }
  PrintIfVerbose("Saving documents...");
  Directory.CreateDirectory(outDirectory);
  foreach (var receipt in receipts)
  {
    var result = await calicoApi.GetDocumentAsync(receipt.ReceiptId);
    if (result.Code == HttpStatusCode.OK && result.Document is not null)
    {
      await File.WriteAllBytesAsync(
          Path.Combine(outDirectory, receipt.FileName + ".pdf"),
          result.Document
          );
    }
    else
    {
      Console.WriteLine($"Could not retrieve document for {receipt.DealName}.\nDocument retrieval code: {result.Code}");
    }
  }
  EndProgram();
}
;

static async Task SaveReceiptIds(List<Debtor> debtors, string path)
{
  using StreamWriter writer = new(path, false, new UTF8Encoding(true));
  await writer.WriteLineAsync("DealName,ReceiptId");
  foreach (Debtor debtor in debtors)
  {
    await writer.WriteLineAsync(string.Join(",", [debtor.DealName, debtor.ReceiptId ?? "NORECEIPT"]));
  }
}

void PrintIfVerbose(string text)
{
  if (verboseMode) Console.WriteLine(text);
}

(var code, string result) = await calicoApi.GetReceipts();
Console.WriteLine($"""
Code: {code}
Resulting XML:
{result}
""");

if (Environment.GetCommandLineArgs().Length < 2)
{
  string endMessage = $@"Details:
    Balance: ${(await calicoApi.GetBalanceAsync()).Balance}

You may have meant to submit one or more documents. Either use 'UCCXML path', or drag a file into the executable.";
  EndProgram(endMessage);
}

string firstArg = Environment.GetCommandLineArgs()[1];
if (firstArg.EndsWith(".csv"))
{
  if (await new StreamReader(firstArg).ReadLineAsync() == "DealName,ReceiptId")
  {
    await HandleReceiptInputAsync(firstArg, Path.Combine(outputPath, "Documents"));
  }
}
