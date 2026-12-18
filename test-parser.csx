using Microsoft.Extensions.Logging.Null Logger;
using PenguinPlank.Infrastructure.Wholesale;
using System.IO;

var parser = new WillaphantEmailParser(NullLogger<WillaphantEmailParser>.Instance);
string emailBody = await File.ReadAllTextAsync("tests/TestData/willaphant-order-sample.html");
var result = await parser.ParseEmailAsync(emailBody, CancellationToken.None);

if (result.IsFailure)
{
    Console.WriteLine($"Error: {result.Error.Message}");
}
else
{
    Console.WriteLine("Success!");
    Console.WriteLine($"Order Number: {result.Value.OrderNumber}");
    Console.WriteLine($"Order Date: {result.Value.OrderDate}");
    Console.WriteLine($"Ship Date: {result.Value.ShipDate}");
    Console.WriteLine($"Retailer: {result.Value.RetailerName}");
    Console.WriteLine($"Line Items: {result.Value.LineItems.Count}");
}
