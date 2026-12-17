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

    [Test]
    public void NonLatin1TagUnknownToTheServiceThrowsNotFoundWithoutDatabase()
    {
        details.TagLookup["OTHER"] = 1;

        var error = Assert.Throws<CoflnetException>(() => details.GetItemIdForTag(NonLatin1Tag));

        Assert.That(error.Slug, Is.EqualTo("item_not_found"));
        AssertOnlyServiceAsked(NonLatin1Tag);
    }

    [Test]
    public void NonLatin1TagUnknownToTheServiceReturnsZeroWithoutDatabaseWhenNotForced()
    {
        details.TagLookup["OTHER"] = 1;

        Assert.That(details.GetItemIdForTag(NonLatin1Tag, false), Is.Zero);
        AssertOnlyServiceAsked(NonLatin1Tag);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void NonLatin1TagKeepsTheServiceErrorWithoutDatabase(bool forceGet)
    {
        details.TagLookup["OTHER"] = 1;
        api.Search = () => Task.FromException<int>(new TimeoutException());

        var error = Assert.Catch(() => details.GetItemIdForTag(NonLatin1Tag, forceGet));

        Assert.That(error.GetBaseException(), Is.TypeOf<TimeoutException>());
        AssertOnlyServiceAsked(NonLatin1Tag);
    }

    [TestCase("HYPERION")]
    [TestCase("Jalapeño Book")]
    [TestCase("Hyperion ✪✪✪✪✪➋")]
    public void TextIsResolvedByTheItemsService(string text)
    {
        details.TagLookup["OTHER"] = 1;
        api.Search = () => Task.FromResult(42);

        Assert.That(details.GetItemIdForTag(text), Is.EqualTo(42));
        AssertOnlyServiceAsked(text);
    }

    [TestCase("HYPERION")]
    [TestCase("Jalapeño Book")]
    [TestCase("HYPERION§")]
    public void Latin1TextUnknownToTheServiceStillUsesTheDatabase(string text)
    {
        details.TagLookup["OTHER"] = 1;

        Assert.Throws<InvalidOperationException>(() => details.GetItemIdForTag(text));
        Assert.That(databaseUses, Is.EqualTo(1));
    }

    [TestCase(null)]
    [TestCase("")]
    public void MissingTagReturnsZero(string tag)
    {
        Assert.That(details.GetItemIdForTag(tag), Is.Zero);
        Assert.That(api.Calls, Is.Empty);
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

    private void AssertOnlyServiceAsked(string text)
    {
        Assert.That(api.Calls, Is.EqualTo(new[] { "ItemsSearchTermIdGetAsync " + text }));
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
