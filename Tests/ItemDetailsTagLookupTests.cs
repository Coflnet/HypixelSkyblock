using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Coflnet.Sky.Core;
using Coflnet.Sky.Items.Client.Api;
using MySqlConnector;
using NUnit.Framework;

namespace Tests;

public class ItemDetailsTagLookupTests
{
    private const string NonLatin1Tag = "§7Grants §d5\uE05B Hunting Fortune §7on";
    private Func<string, MySqlConnection> originalFactory;
    private FakeItemsApi api;
    private ItemDetails details;
    private int databaseUses;

    [SetUp]
    public void Setup()
    {
        databaseUses = 0;
        originalFactory = HypixelContext.ConnectionFactory;
        HypixelContext.ConnectionFactory = _ =>
        {
            databaseUses++;
            throw new InvalidOperationException("database used");
        };
        var client = DispatchProxy.Create<IItemsApi, FakeItemsApi>();
        api = (FakeItemsApi)(object)client;
        details = new ItemDetails(client);
    }

    [TearDown]
    public void TearDown()
    {
        HypixelContext.ConnectionFactory = originalFactory;
    }

    [TestCase(NonLatin1Tag)]
    [TestCase("HYPERION§")]
    public void NonAsciiTagThrowsNotFoundWithoutAnyLookup(string tag)
    {
        var error = Assert.Throws<CoflnetException>(() => details.GetItemIdForTag(tag));

        Assert.That(error.Slug, Is.EqualTo("item_not_found"));
        AssertNoLookup();
    }

    [TestCase(NonLatin1Tag)]
    [TestCase("HYPERION§")]
    public void NonAsciiTagReturnsZeroWithoutAnyLookupWhenNotForced(string tag)
    {
        Assert.That(details.GetItemIdForTag(tag, false), Is.Zero);
        AssertNoLookup();
    }

    [TestCase(null)]
    [TestCase("")]
    public void MissingTagReturnsZero(string tag)
    {
        Assert.That(details.GetItemIdForTag(tag), Is.Zero);
        AssertNoLookup();
    }

    [Test]
    public void AsciiTagIsResolvedByTheItemsService()
    {
        details.TagLookup["OTHER"] = 1;
        api.Search = () => Task.FromResult(42);

        Assert.That(details.GetItemIdForTag("HYPERION"), Is.EqualTo(42));
        Assert.That(api.Calls, Is.EqualTo(new[] { "ItemsSearchTermIdGetAsync HYPERION" }));
        Assert.That(databaseUses, Is.Zero);
    }

    [Test]
    public void AsciiTagFallsBackToTheDatabaseWhenTheItemsServiceFails()
    {
        details.TagLookup["OTHER"] = 1;
        api.Search = () => Task.FromException<int>(new TimeoutException());

        Assert.Throws<InvalidOperationException>(() => details.GetItemIdForTag("HYPERION"));
        Assert.That(databaseUses, Is.EqualTo(1));
    }

    private void AssertNoLookup()
    {
        Assert.That(api.Calls, Is.Empty);
        Assert.That(databaseUses, Is.Zero);
    }

    public class FakeItemsApi : DispatchProxy
    {
        public List<string> Calls { get; } = new();
        public Func<Task<int>> Search { get; set; } = () => Task.FromResult(0);

        protected override object Invoke(MethodInfo method, object[] args)
        {
            Calls.Add($"{method.Name} {args[0]}");
            if (method.Name == nameof(IItemsApi.ItemsSearchTermIdGetAsync))
                return Search();
            throw new NotSupportedException(method.Name);
        }
    }
}
