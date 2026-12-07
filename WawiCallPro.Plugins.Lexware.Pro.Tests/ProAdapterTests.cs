using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Capabilities;
using WawiCallPro.Interfaces.Directory;
using WawiCallPro.Interfaces.Common;
using WawiCallPro.Interfaces.Parties;
using WawiCallPro.Core.Companies;
using WawiCallPro.Core.Threading;
using WawiCallPro.Interfaces.Hosting;

namespace WawiCallPro.Plugins.Lexware.Pro.Tests;

[TestClass]
public sealed class ProAdapterTests
{
    [TestMethod]
    [DataRow(2001, ProFailure.ClientKeyMissing)]
    [DataRow(2002, ProFailure.ClientKeyUnknown)]
    [DataRow(2003, ProFailure.ClientKeyUnauthorized)]
    [DataRow(2004, ProFailure.PermissionDenied)]
    [DataRow(2005, ProFailure.ClientConfigurationExpired)]
    [DataRow(2006, ProFailure.ClientConfigurationMissing)]
    [DataRow(2007, ProFailure.ClientConfigurationInvalid)]
    [DataRow(1005, ProFailure.AuthenticationFailed)]
    [DataRow(1006, ProFailure.AuthenticationFailed)]
    [DataRow(987654, ProFailure.InvalidResponse)]
    public async Task TokenFailuresKeepOnlyDocumentedClassificationAndNeverQueryCompanies(int code, ProFailure expected)
    {
        var handler = new ScriptedHandler((_, _) => Task.FromResult(Json(JsonSerializer.Serialize(new {
            data = new { token = (string?)null }, errors = new[] { new { message = "synthetic-private-password-token-client-key", extensions = new { code } } }
        }))));
        await using var provider = Build(handler);
        var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync());
        Assert.AreEqual(expected, error.Failure); Assert.AreEqual(1, handler.Requests.Count);
        Assert.DoesNotContain("synthetic-private", error.ToString());
        Assert.AreNotEqual(WawiCallPro.Plugin.Windows.PluginCompanyFailure.Unknown, error.CompanyFailure);
    }

    [TestMethod]
    public async Task ConnectionFailureAndTimeoutAreNotMisreportedAsBadCredentials()
    {
        foreach (var timeout in new[] { false, true })
        {
            var handler = new ScriptedHandler((_, _) => throw (timeout ? new TaskCanceledException("synthetic-private") : new HttpRequestException("synthetic-private")));
            await using var provider = Build(handler);
            var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync());
            Assert.AreEqual(timeout ? ProFailure.Timeout : ProFailure.ApiUnavailable, error.Failure);
            Assert.DoesNotContain("synthetic-private", error.ToString());
        }
    }

    [TestMethod]
    public async Task ConnectionReadinessIsLocalAndMissingCredentialsDoNotMakeHttpRequests()
    {
        var handler = DefaultHandler("{\"data\":{\"companies\":[]}}");
        await using var missing = Build(handler, options: new ProConnectionOptions());
        var directory = missing.GetRequiredService<IBusinessDirectory>();
        Assert.IsFalse(((IBusinessDirectoryConnectionState)directory).IsConnectionConfigured);
        Assert.IsFalse(new LexwarePlugin(null!, directory, missing.GetRequiredService<IProDirectoryFactory>()).IsConnectionConfigured);
        Assert.IsEmpty(handler.Requests);
        var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => directory.GetCompaniesAsync());
        Assert.AreEqual(ProFailure.ConfigurationRequired, error.Failure);
        Assert.IsEmpty(handler.Requests);
        var readyHandler = DefaultHandler("{\"data\":{\"companies\":[]}}");
        await using var ready = Build(readyHandler);
        Assert.IsTrue(((IBusinessDirectoryConnectionState)ready.GetRequiredService<IBusinessDirectory>()).IsConnectionConfigured);
        Assert.IsEmpty(readyHandler.Requests);
    }
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WawiCallPro-pro-adapter-" + Guid.NewGuid().ToString("N"));
    private static readonly Uri ApiUrl = new("https://isolated.invalid:9710");
    private static ProConnectionOptions Credentials { get; } = new()
    {
        ApiUrl = ApiUrl, InstallationId = "isolated-installation", Username = "synthetic-user",
        Password = "synthetic-password", ClientKey = "{11111111-1111-1111-1111-111111111111}"
    };

    [TestMethod]
    [DataRow(PartyKind.Customer, "invoiceAddress", "updateCustomerInvoiceAddress")]
    [DataRow(PartyKind.Supplier, "orderAddress", "updateSupplierOrderAddress")]
    public async Task MasterDataWritesOnlyChangedFieldsInTheSelectedCompany(PartyKind kind, string address, string mutation)
    {
        var telephone = "0100";
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.StartsWith("mutation", StringComparison.Ordinal))
            {
                telephone = "0200";
                return Task.FromResult(Json("""{"data":{"updated":{"party":{"id":11}}}}"""));
            }
            var data = new Dictionary<string, object?>
            {
                ["id"] = 11, ["number"] = "00042", ["contactPersons"] = Array.Empty<object>(),
                ["additionalAddresses"] = Array.Empty<object>(), ["invoiceAddress"] = null, ["shippingAddress"] = null
            };
            data[address] = new { company = "Testfirma", telephone, fax = "0099" };
            return Task.FromResult(Json("{\"data\":{\"party\":" + JsonSerializer.Serialize(data) + "}}"));
        });
        await using var provider = Build(handler);
        var directory = (IPartyMasterDataDirectory)provider.GetRequiredService<IBusinessDirectory>();
        var key = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "2"), kind, "11");
        var original = (await directory.GetMasterDataAsync(key, default))!;
        var saved = await directory.SaveMasterDataAsync(original, original.Fields with { Telephone = "0200" }, default);
        Assert.AreEqual(key, saved.Party.Key);
        Assert.AreEqual("0200", saved.Fields.Telephone);
        Assert.IsTrue(saved.Address.Phones.Any(phone => phone.Kind == PhoneKind.Fax && phone.OriginalValue == "0099"));
        await Assert.ThrowsExactlyAsync<PartyMasterDataConflictException>(() =>
            directory.SaveMasterDataAsync(original, original.Fields with { Telephone = "0300" }, default));
        var write = handler.Requests.Single(request => request.Query.StartsWith("mutation", StringComparison.Ordinal));
        Assert.AreEqual("2", write.Headers["CompanyId"]);
        Assert.Contains(mutation, write.Query);
        var entity = kind == PartyKind.Customer ? "customer" : "supplier";
        Assert.Contains($"input: {{ data: {{ {entity}Id: 11, {address}: {{ telephone: \"0200\" }} }} }}", write.Query);
        Assert.DoesNotContain("fax:", write.Query);
        Assert.DoesNotContain("email:", write.Query);
    }

    [TestMethod]
    [DataRow(PartyKind.Customer, "customer", "updateCustomerContactPerson")]
    [DataRow(PartyKind.Supplier, "supplier", "updateSupplierContactPerson")]
    public async Task ContactChangesUseTheSelectedOwnerAndContact(PartyKind kind, string entity, string mutation)
    {
        var fields = "salutation title firstName lastName position department email1 email2 phone1 phone2 mobil fax comment"
            .Split(' ').ToDictionary(key => key, _ => (object?)null);
        fields["id"] = 25;
        fields["phone1"] = "0100";
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.StartsWith("mutation", StringComparison.Ordinal))
            {
                Assert.Contains(mutation, request.Query);
                Assert.Contains("data: { id: 11, contactPerson: { id: 25, phone1: \"0200\" } }", request.Query);
                Assert.Contains($"party: {entity} {{ id }}", request.Query);
                fields["phone1"] = "0200";
                return Task.FromResult(Json("""{"data":{"updated":{"party":{"id":11},"errors":[]}}}"""));
            }
            return Task.FromResult(Json(JsonSerializer.Serialize(new { data = new { party = new { id = 11, contactPersons = new[] { fields } } } })));
        });
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<ProBusinessDirectory>();
        var owner = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "2"), kind, "11");
        const System.Reflection.BindingFlags methods = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var read = typeof(ProBusinessDirectory).GetMethod("ReadContactFieldsAsync", methods)!;
        var save = typeof(ProBusinessDirectory).GetMethod("SaveContactFieldsAsync", methods)!;
        var original = (await (Task<Dictionary<int, string[]>>)read.Invoke(directory, [owner, CancellationToken.None])!)[25];
        var revised = (string[])original.Clone();
        revised[8] = "0200";
        Task Save() => (Task)save.Invoke(directory, [owner, 25, original, revised, CancellationToken.None])!;
        await Save();
        await Assert.ThrowsExactlyAsync<PartyMasterDataConflictException>(
            Save);
        Assert.AreEqual("2", handler.Requests.Single(request => request.Query.StartsWith("mutation", StringComparison.Ordinal)).Headers["CompanyId"]);
    }

    [TestMethod]
    public async Task RecordTagsUseCatalogIdsAndVerifyBothChanges()
    {
        var assigned = new HashSet<int> { 4 };
        var creations = 0;
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.Contains("createTag", StringComparison.Ordinal))
            {
                Assert.Contains("name: \"Neu\"", request.Query);
                Assert.Contains("tagColorId: 7", request.Query);
                creations++;
                return Task.FromResult(Json("""{"data":{"result":{"value":{"id":9,"name":"Neu"},"errors":[]}}}"""));
            }
            if (request.Query.Contains("tagColors", StringComparison.Ordinal))
                return Task.FromResult(Json("""{"data":{"tagColors":[{"id":7,"color":"#B52E40"}]}}"""));
            if (request.Query.Contains("addTagsToCustomer", StringComparison.Ordinal))
            {
                Assert.Contains("customerId: 11", request.Query);
                Assert.Contains("tagIds: [9]", request.Query);
                assigned.Add(9);
            }
            else if (request.Query.Contains("removeTagsFromCustomer", StringComparison.Ordinal))
            {
                Assert.Contains("tagIds: [4]", request.Query);
                assigned.Remove(4);
            }
            else if (request.Query.Contains("party:", StringComparison.Ordinal))
                return Task.FromResult(Json(JsonSerializer.Serialize(new { data = new { party = new { id = 11, tags = assigned.Select(id => new { id }) } } })));
            else return Task.FromResult(Json(creations == 0 ? """{"data":{"tags":[{"id":4,"name":"Alt"}]}}"""
                : """{"data":{"tags":[{"id":4,"name":"Alt"},{"id":9,"name":"Neu","tagColor":{"id":7,"color":"#B52E40"}}]}}"""));
            return Task.FromResult(Json("""{"data":{"result":{"value":{"id":11},"errors":[]}}}"""));
        });
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<ProBusinessDirectory>();
        var owner = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "2"), PartyKind.Customer, "11");
        var create = typeof(ProBusinessDirectory).GetMethod("CreateRecordTagAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var readColors = typeof(ProBusinessDirectory).GetMethod("ReadRecordTagColorsAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var palette = await (Task<List<Quantarix.Lexware.APIService.Models.TagColor>>)readColors.Invoke(directory, [owner, CancellationToken.None])!;
        Assert.AreEqual(7, palette.Single().Id);
        await (Task)create.Invoke(directory, [owner, "Neu", 7, CancellationToken.None])!;
        await (Task)create.Invoke(directory, [owner, "neu", 0, CancellationToken.None])!;
        await Assert.ThrowsExactlyAsync<PartyMasterDataValidationException>(
            () => (Task)create.Invoke(directory, [owner, "Neu", 8, CancellationToken.None])!);
        Assert.AreEqual(1, creations);
        var method = typeof(ProBusinessDirectory).GetMethod("SaveRecordTagsAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await (Task)method.Invoke(directory, [owner, new HashSet<int> { 4 }, new HashSet<int> { 9 }, CancellationToken.None])!;
        CollectionAssert.AreEqual(new[] { 9 }, assigned.ToArray());
    }

    [TestMethod]
    public async Task SupplierPaymentMethodUsesEnumAndLeavesSealedConditionsAlone()
    {
        var method = "BANK_TRANSFER";
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.StartsWith("mutation", StringComparison.Ordinal))
            {
                Assert.Contains("updateSupplier(input: { data: { id: 11, paymentMethod: DIRECT_DEBIT }", request.Query);
                method = "DIRECT_DEBIT";
                return Task.FromResult(Json("""{"data":{"updated":{"party":{"id":11},"errors":[]}}}"""));
            }
            if (request.Query.Contains("paymentTerms", StringComparison.Ordinal))
                return Task.FromResult(Json("""{"data":{"paymentTerms":[]}}"""));
            return Task.FromResult(Json(JsonSerializer.Serialize(new
            {
                data = new { party = new { id = 11, paymentTermName = "Netto", discountPercent = 0, paymentMethod = method, bankingDirectDebitAuthorization = 0 } }
            })));
        });
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<ProBusinessDirectory>();
        var owner = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "2"), PartyKind.Supplier, "11");
        const System.Reflection.BindingFlags methods = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var read = typeof(ProBusinessDirectory).GetMethod("ReadPaymentTermsSectionAsync", methods)!;
        var save = typeof(ProBusinessDirectory).GetMethod("SavePaymentTermsSectionAsync", methods)!;
        var original = await (Task<WawiCallPro.Plugin.Windows.PartyRecordField[]>)read.Invoke(directory, [owner, CancellationToken.None])!;
        Assert.IsFalse(original[0].CanWrite);
        var draft = original.Select(field => field.Value).ToArray();
        draft[5] = "Lastschrift";
        var saved = await (Task<WawiCallPro.Plugin.Windows.PartyRecordField[]>)save.Invoke(directory, [owner, original, draft, CancellationToken.None])!;
        Assert.AreEqual("Lastschrift", saved[5].Value);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task CustomerConditionUsesCatalogIdentityAndUpdatesDisplayedTerms(bool writable)
    {
        var term = "Netto 10";
        var discount = 1m;
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.StartsWith("mutation", StringComparison.Ordinal))
            {
                Assert.Contains("updateCustomer(input: { data: { id: 11, paymentTermId: 7, discountPercent: 3", request.Query);
                term = "Netto 30";
                discount = 3m;
                return Task.FromResult(Json("""{"data":{"updated":{"party":{"id":11},"errors":[]}}}"""));
            }
            if (request.Query.Contains("__type", StringComparison.Ordinal))
                return Task.FromResult(Json(writable ? """{"data":{"input":{"inputFields":[{"name":"paymentTermId"},{"name":"discountPercent"}]}}}"""
                    : """{"data":{"input":{"inputFields":[{"name":"matchcode"}]}}}"""));
            if (request.Query.Contains("paymentTerms", StringComparison.Ordinal))
                return Task.FromResult(Json("""{"data":{"paymentTerms":[{"id":2,"name":"Netto 10","daysOfGrace":10},{"id":7,"name":"Netto 30","daysOfGrace":30,"skontoDays":8,"skontoPercent":2}]}}"""));
            return Task.FromResult(Json(JsonSerializer.Serialize(new { data = new { party = new { id = 11, paymentTermName = term, discountPercent = discount } } })));
        });
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<ProBusinessDirectory>();
        var owner = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "2"), PartyKind.Customer, "11");
        const System.Reflection.BindingFlags methods = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var read = typeof(ProBusinessDirectory).GetMethod("ReadPaymentTermsSectionAsync", methods)!;
        var save = typeof(ProBusinessDirectory).GetMethod("SavePaymentTermsSectionAsync", methods)!;
        var original = await (Task<WawiCallPro.Plugin.Windows.PartyRecordField[]>)read.Invoke(directory, [owner, CancellationToken.None])!;
        Assert.AreEqual(writable, original[0].CanWrite);
        Assert.AreEqual(writable, original[1].CanWrite);
        Assert.IsFalse(original[2].CanWrite);
        Assert.AreEqual("10", original[2].Value);
        if (writable)
        {
            var draft = original.Select(field => field.Value).ToArray();
            draft[0] = "Netto 30";
            draft[1] = "3";
            var updated = await (Task<WawiCallPro.Plugin.Windows.PartyRecordField[]>)save.Invoke(directory, [owner, original, draft, CancellationToken.None])!;
            Assert.AreEqual("30", updated[2].Value);
            Assert.AreEqual("8", updated[4].Value);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ElectronicInvoiceEditorDependsOnAvailableCustomerSchema(bool supportsElectronicInvoice)
    {
        var routing = "Alt";
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.StartsWith("mutation", StringComparison.Ordinal))
            {
                Assert.Contains("updateCustomerElectronicInvoice(input: { data: { customerId: 11, electronicInvoiceRoutingId: \"Neu\"", request.Query);
                routing = "Neu";
                return Task.FromResult(Json("""{"data":{"updated":{"party":{"id":11},"errors":[]}}}"""));
            }
            if (request.Query.Contains("usesElectronicInvoice", StringComparison.Ordinal) && !supportsElectronicInvoice)
                return Task.FromResult(Json("""{"errors":[{"message":"Cannot query field usesElectronicInvoice"}]}"""));
            return Task.FromResult(Json(JsonSerializer.Serialize(new
            {
                data = new { party = new { id = 11, invoiceAddress = new { company = "Kunde", firstName = "", lastName = "", email = "test@example.invalid" },
                    usesElectronicInvoice = true, useElectronicInvoice = 1, electronicInvoiceShipmentType = "ZUGFERD_EN16931",
                    electronicInvoiceAddAttachmentsToMail = true, electronicInvoiceCountryCode = "DE", electronicInvoiceRoutingId = routing } }
            })));
        });
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<ProBusinessDirectory>();
        var owner = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "2"), PartyKind.Customer, "11");
        const System.Reflection.BindingFlags methods = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var read = typeof(ProBusinessDirectory).GetMethod("ReadInvoiceSectionAsync", methods)!;
        var save = typeof(ProBusinessDirectory).GetMethod("SaveInvoiceSectionAsync", methods)!;
        var original = await (Task<WawiCallPro.Plugin.Windows.PartyRecordField[]>)read.Invoke(directory, [owner, CancellationToken.None])!;
        Assert.AreEqual(supportsElectronicInvoice, original[6].CanWrite);
        Assert.IsFalse(original[1].CanWrite);
        if (supportsElectronicInvoice)
        {
            var draft = original.Select(field => field.Value).ToArray();
            draft[6] = "Neu";
            await (Task)save.Invoke(directory, [owner, original, draft, CancellationToken.None])!;
        }
        Assert.AreEqual(supportsElectronicInvoice ? "Neu" : "Alt", routing);
    }

    [TestMethod]
    public async Task CustomerPriceWritePreservesOtherArticlesAndScalePrices()
    {
        var amount = 12m;
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.StartsWith("mutation", StringComparison.Ordinal))
            {
                Assert.Contains("updateCustomerPrices(input: { data: { customerId: 11", request.Query);
                Assert.Contains("articleId: 5, salesPrice: 15, scalePrice1: 10, scalePrice2: null, scalePrice3: null", request.Query);
                Assert.Contains("articleId: 8, salesPrice: 30, scalePrice1: 25", request.Query);
                amount = 15m;
                return Task.FromResult(Json("""{"data":{"updated":{"party":{"id":11},"errors":[]}}}"""));
            }
            return Task.FromResult(Json(JsonSerializer.Serialize(new
            {
                data = new { party = new { id = 11, prices = new[]
                {
                    new { articleId = 5, article = new { number = "A5", name = "Artikel" }, salesPrice = amount, scalePrice1 = 10m, scalePrice2 = (decimal?)null, scalePrice3 = (decimal?)null },
                    new { articleId = 8, article = new { number = "A8", name = "Artikel" }, salesPrice = 30m, scalePrice1 = 25m, scalePrice2 = (decimal?)null, scalePrice3 = (decimal?)null }
                } } }
            })));
        });
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<ProBusinessDirectory>();
        var owner = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "2"), PartyKind.Customer, "11");
        const System.Reflection.BindingFlags methods = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var read = typeof(ProBusinessDirectory).GetMethod("ReadCustomerPricesAsync", methods)!;
        var save = typeof(ProBusinessDirectory).GetMethod("SaveCustomerPricesAsync", methods)!;
        var original = await (Task<WawiCallPro.Plugin.Windows.PartyRecordField[]>)read.Invoke(directory, [owner, CancellationToken.None])!;
        var draft = original.Select(field => field.Value).ToArray();
        draft[0] = "15";
        await (Task)save.Invoke(directory, [owner, original, draft, CancellationToken.None])!;
        Assert.AreEqual(15m, amount);
    }

    [TestMethod]
    [DataRow(PartyKind.Customer, "Customer", "customer")]
    [DataRow(PartyKind.Supplier, "Supplier", "supplier")]
    public async Task BankFieldsValidateIbanAndWriteOnlyTheChangedBankName(PartyKind kind, string title, string entity)
    {
        var bankName = "Alt";
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.StartsWith("mutation", StringComparison.Ordinal))
            {
                Assert.Contains($"update{title}BankAccount", request.Query);
                Assert.Contains($"{entity}Id: 11, bankAccount: {{ bankName: \"Neu\" }}", request.Query);
                bankName = "Neu";
                return Task.FromResult(Json("""{"data":{"updated":{"party":{"id":11},"errors":[]}}}"""));
            }
            return Task.FromResult(Json(JsonSerializer.Serialize(new
            {
                data = new { party = new { id = 11, bankAccount = new { iban = "DE89370400440532013000", bic = "",
                    bankName, accountOwner = "", differentOwner = false, accountNumber = "123456789", codeNumber = 37040044 } } }
            })));
        });
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<ProBusinessDirectory>();
        var owner = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "2"), kind, "11");
        const System.Reflection.BindingFlags methods = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var read = typeof(ProBusinessDirectory).GetMethod("ReadBankSectionAsync", methods)!;
        var saved = typeof(ProBusinessDirectory).GetMethod("SaveBankSectionAsync", methods)!;
        var original = await (Task<WawiCallPro.Plugin.Windows.PartyRecordField[]>)read.Invoke(directory, [owner, CancellationToken.None])!;
        Assert.AreEqual("•••• 6789", original[5].Value);
        Assert.IsFalse(original[5].CanWrite);
        Assert.AreEqual("37040044", original[6].Value);
        var draft = original.Select(field => field.Value).ToArray();
        draft[0] = "DE00370400440532013000";
        Task Save() => (Task)saved.Invoke(directory, [owner, original, draft, CancellationToken.None])!;
        await Assert.ThrowsExactlyAsync<PartyMasterDataValidationException>(Save);
        draft[0] = original[0].Value;
        draft[2] = "Neu";
        await Save();
        Assert.AreEqual("2", handler.Requests.Single(request => request.Query.StartsWith("mutation", StringComparison.Ordinal)).Headers["CompanyId"]);
    }

    [TestMethod]
    [DataRow(PartyKind.Customer, "CUSTOMER", "customer")]
    [DataRow(PartyKind.Supplier, "SUPPLIER", "supplier")]
    public async Task NamedRecordFieldCanBeClearedWithoutOverwritingOtherSlots(PartyKind kind, string type, string entity)
    {
        var value = "Alt";
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.StartsWith("mutation", StringComparison.Ordinal))
            {
                Assert.Contains($"{entity}Id: 11, userDefinedFields: {{ userDefined2: \"\" }}", request.Query);
                value = "";
                return Task.FromResult(Json("""{"data":{"updated":{"party":{"id":11},"errors":[]}}}"""));
            }
            if (!request.Query.Contains("party:", StringComparison.Ordinal))
                return Task.FromResult(Json(JsonSerializer.Serialize(new
                {
                    data = new { userDefinedFields = new[] { new { number = 2, name = "Referenz", type } } }
                })));
            return Task.FromResult(Json(JsonSerializer.Serialize(new
            {
                data = new { party = new { id = 11, userDefinedFields = Array.Empty<object>(),
                    userDefined1 = "Nur Anzeige", userDefined2 = value, userDefined3 = "", userDefined4 = "", userDefined5 = "", userDefined6 = "" } }
            })));
        });
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<ProBusinessDirectory>();
        var owner = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "2"), kind, "11");
        const System.Reflection.BindingFlags methods = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var read = (Task)typeof(ProBusinessDirectory).GetMethod("ReadRecordCustomFieldsAsync", methods)!
            .Invoke(directory, [owner, CancellationToken.None])!;
        await read;
        var original = read.GetType().GetProperty("Result")!.GetValue(read)!;
        var save = typeof(ProBusinessDirectory).GetMethod("SaveRecordCustomFieldsAsync", methods)!;
        Task Save(params string[] changes) => (Task)save.Invoke(directory, [owner, original, changes, CancellationToken.None])!;
        await Assert.ThrowsExactlyAsync<PartyMasterDataValidationException>(() => Save("Nicht zulässig", "Alt"));
        await Save("Nur Anzeige", "");
        var write = handler.Requests.Single(request => request.Query.StartsWith("mutation", StringComparison.Ordinal));
        Assert.AreEqual("2", write.Headers["CompanyId"]);
        Assert.DoesNotContain("userDefined1", write.Query);
    }

    [TestMethod]
    public async Task AllCustomerMailFieldsAndContactSecondMailKeepTheirExactOwnersAndSources()
    {
        const string record = """
            {"id":1,"number":"00042","invoiceAddress":{"email":"main@example.test","email2":"second@example.test","telephone":"1","telephone2":"2","telephone3":"3","cellphone":"4","fax":"5"},
             "shippingAddress":{"email":"ship@example.test","email2":"ship2@example.test"},
             "additionalAddresses":[{"id":101,"businessPartnerId":1,"email":"extra@example.test","email2":"extra2@example.test"}],
             "contactPersons":[{"id":7,"email1":"contact@example.test","email2":"contact2@example.test","phone1":"6","phone2":"7","mobil":"8","fax":"9"}]}
            """;
        var handler = AddressHandler(record); await using var provider = Build(handler);
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1");
        var directory = provider.GetRequiredService<IBusinessDirectory>(); var page = await directory.GetPartiesAsync(new(company, new(), Kind: PartyKind.Customer));
        var owner = page.Page.Items.Single(item => item.Key.Kind == PartyKind.Customer);
        var contact = (await directory.GetPartyAsync(new(company, PartyKind.CustomerContact, "7", "1")))!;
        Assert.AreEqual(Party.CurrentContactFieldsVersion, owner.ContactFieldsVersion); Assert.HasCount(6, owner.Emails);
        Assert.IsTrue(owner.Emails.Any(item => item.Source == new SourceField("fk_anschrift", "101", "email2") && item.OriginalValue == "extra2@example.test"));
        Assert.HasCount(2, contact.Emails); Assert.AreEqual("1", contact.Key.OwnerExternalId);
        Assert.AreEqual(new SourceField("fk_kontaktperson", "7", "email2"), contact.Emails[1].Source);
        Assert.HasCount(5, owner.Addresses.Single(item => item.Kind == AddressKind.Billing).Phones); Assert.HasCount(4, contact.Phones);
        var reloaded = await directory.GetPartyAsync(contact.Key); CollectionAssert.AreEqual(contact.Emails.ToArray(), reloaded!.Emails.ToArray());
        StringAssert.Contains(handler.Requests.Last().Query, "email1 email2");
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public async Task SupplierContactsAlsoExposeBothMailsAndInvoiceOverrideRetainsItsEnableFlag(int enabled)
    {
        var record = """
            {"id":1,"number":"00042","invoiceAddress":{"email":"owner@example.test"},"shippingAddress":{"exists":true,"email":"shipping@example.test"},
             "orderAddress":{"email":"owner@example.test"},"electronicInvoiceRecipientEmail":"billing@example.test","useElectronicInvoiceRecipientEmail":ENABLED,
             "contactPersons":[{"id":7,"email1":"first@example.test","email2":"second@example.test","phone1":"1","phone2":"2","mobil":"3","fax":"4"}]}
            """.Replace("ENABLED", enabled.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        var handler = AddressHandler(record); await using var provider = Build(handler);
        var page = await provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(new(new(LexwareProductLine.Pro,"isolated-installation","1"), new(), Kind: PartyKind.SupplierContact));
        var contact = page.Page.Items.Single(); Assert.HasCount(2, contact.Emails); Assert.HasCount(4, contact.Phones); Assert.AreEqual("1", contact.Key.OwnerExternalId);
        var owner = await provider.GetRequiredService<IBusinessDirectory>().GetPartyAsync(new(contact.Key.Company, PartyKind.Supplier, "1"));
        Assert.HasCount(3, owner!.Emails); Assert.AreEqual(enabled != 0, owner.Emails.Single(item => item.Source.FieldName == "electronicInvoiceRecipientEmail").UseForMatching);
        var query = handler.Requests.Last().Query;
        Assert.IsFalse(query.Contains("orderAddress { email2", StringComparison.Ordinal)); StringAssert.Contains(query, "email1 email2");
    }

    [TestMethod]
    public async Task CapabilitiesCheckAuthorizedCompanyAndKeepRoleLimits()
    {
        var handler = new ScriptedHandler((request, _) => Task.FromResult(IsLogin(request)
            ? Json("""{"data":{"token":"opaque-token"}}""")
            : request.Query.Contains("companies", StringComparison.Ordinal)
                ? Json("""{"data":{"companies":[{"id":1,"name":"Test"}]}}""")
                : Json("""{"data":{"company":{"companyName1":"Test"}}}""")));
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1");
        var report = await directory.GetCapabilitiesAsync(company);
        Assert.AreEqual(company, report.Context!.Company);
        Assert.AreEqual(FeatureAvailability.Supported, report.Context.Customers.GetAvailability(BusinessFeature.AdditionalAddresses));
        Assert.AreEqual(FeatureAvailability.Partial, report.Context.Suppliers.GetAvailability(BusinessFeature.AdditionalAddresses));
        Assert.AreEqual(FeatureAvailability.Partial, report.GetAvailability(BusinessFeature.AdditionalAddresses));
        Assert.AreEqual(FeatureAvailability.Unsupported, report.GetAvailability(BusinessFeature.Orders));
        Assert.AreEqual(FeatureAvailability.Partial, report.GetAvailability(BusinessFeature.UpdateAddresses));
        Assert.AreEqual(FeatureAvailability.Partial, report.GetAvailability(BusinessFeature.UpdateMasterData));
        Assert.AreEqual(Enum.GetValues<BusinessFeature>().Length, report.Entries.Count);
        Assert.AreEqual("1", handler.Requests.Last().Headers["CompanyId"]);
        var restored = JsonSerializer.Deserialize<CapabilitySet>(JsonSerializer.Serialize(report))!;
        Assert.AreEqual(company, restored.Context!.Company);
        Assert.AreEqual(FeatureAvailability.Partial, restored.Context.Suppliers.GetAvailability(BusinessFeature.AdditionalAddresses));
        await Assert.ThrowsExactlyAsync<ProAdapterException>(() => directory.GetCapabilitiesAsync(
            new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "2")));
        await Assert.ThrowsExactlyAsync<ProAdapterException>(() => directory.GetCapabilitiesAsync(
            new CompanyKey(LexwareProductLine.Pro, "other", "1")));
    }

    [TestMethod]
    public async Task CapabilitiesDoNotHideApiFailureOrCancellation()
    {
        await using var provider = Build(DefaultHandler("""{"errors":[{"extensions":{"code":"2001"}}]}"""));
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1");
        await Assert.ThrowsExactlyAsync<ProAdapterException>(() => directory.GetCapabilitiesAsync(company));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => directory.GetCapabilitiesAsync(company, cancellation.Token));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CapabilitiesDoNotPublishWhenScopedCompanyReadFailsOrIsCancelled(bool cancel)
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.Contains("companies", StringComparison.Ordinal))
                return Task.FromResult(Json("""{"data":{"companies":[{"id":1,"name":"Test"}]}}"""));
            if (cancel) cancellation.Cancel();
            return Task.FromResult(Json(cancel ? """{"data":{"company":{"companyName1":"Late"}}}"""
                : """{"errors":[{"extensions":{"code":"2001"}}]}"""));
        });
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1");
        if (cancel)
            await Assert.ThrowsAsync<OperationCanceledException>(() => directory.GetCapabilitiesAsync(company, cancellation.Token));
        else
            await Assert.ThrowsExactlyAsync<ProAdapterException>(() => directory.GetCapabilitiesAsync(company));
    }

    [TestMethod]
    public void PluginModuleConsumesHostConnectionSettingsWithoutSourceAccess()
    {
        var services = new ServiceCollection();
        new ProPluginServices().ConfigureServices(services);
        services.AddSingleton<WawiCallPro.Interfaces.Plugins.IPluginConnectionConfiguration>(new ConnectionSettings());
        using var provider = services.BuildServiceProvider();
        var settings = provider.GetRequiredService<ProConnectionOptions>();
        Assert.AreEqual("synthetic-from-host", settings.Password);
        Assert.AreEqual("host-installation", settings.InstallationId);
        Assert.AreEqual(42, settings.TimeoutSeconds);
    }

    private sealed class ConnectionSettings : WawiCallPro.Interfaces.Plugins.IPluginConnectionConfiguration
    {
        public WawiCallPro.Interfaces.Plugins.ProConnectionConfiguration? ReadPro() => new()
        {
            ApiUrl = new Uri("https://isolated.invalid"), Username = "test-user", Password = "synthetic-from-host",
            ClientKey = "{44444444-4444-4444-4444-444444444444}", InstallationId = "host-installation", TimeoutSeconds = 42
        };
        public string? ReadFinOfficeInstallationId() => throw new AssertFailedException("Wrong product settings requested.");
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [TestMethod]
    public async Task CompanyCatalogUsesRealApiClientAndOnlyAuthorizedCompanyIds()
    {
        var store = CreateStore();
        WriteCompany(store, "1", "Lokaler Name");
        WriteCompany(store, "2", "Name aus PropertyStore");
        WriteCompany(store, "99", "Nicht freigegebene Firma");
        var handler = new ScriptedHandler((request, _) => Task.FromResult(IsLogin(request) ? Json("""{"data":{"token":"opaque-token"}}""")
            : Json("""{"data":{"companies":[{"id":2,"name":null},{"id":1,"name":"API-Name"}]}}""")));
        await using var provider = Build(handler, store);
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var companies = await directory.GetCompaniesAsync();
        Assert.AreEqual(2, companies.Length);
        Assert.AreEqual("API-Name", companies[0].DisplayName);
        Assert.AreEqual("Name aus PropertyStore", companies[1].DisplayName);
        Assert.AreEqual(new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "2"), companies[1].Key);
        Assert.IsFalse(handler.Requests.Last().Headers.ContainsKey("CompanyId"));
        Assert.IsTrue(handler.Requests.All(request => request.Headers["ClientKey"] == Credentials.ClientKey));
        Assert.IsFalse(Credentials.ToString().Contains("synthetic-password", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task SuccessfulEmptyApiCatalogStaysEmptyDespiteLocalCompanies()
    {
        var store = CreateStore(); WriteCompany(store, "1", "Nur lokal");
        await using var provider = Build(DefaultHandler("""{"data":{"companies":[]}}"""), store);
        Assert.AreEqual(0, (await provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync()).Length);
    }

    [TestMethod]
    [DataRow("{\"data\":{}}")]
    [DataRow("{\"data\":{\"companies\":null}}")]
    [DataRow("{\"data\":{\"companies\":[]},\"errors\":[{\"message\":\"private-server-secret\"}]}")]
    [DataRow("{\"data\":{\"companies\":[{\"id\":1,\"name\":\"A\"},{\"id\":1,\"name\":\"B\"}]}}")]
    [DataRow("{\"data\":{\"companies\":[{\"id\":0,\"name\":\"A\"}]}}")]
    [DataRow("{\"data\":{\"companies\":[{\"id\":1,\"name\":null}]}}")]
    [DataRow("not-json")]
    [DataRow("{\"data\":{\"companies\":[]},\"errors\":{\"message\":\"private-server-secret\"}}")]
    public async Task MalformedPartialOrInconsistentResultsNeverBecomeEmptySuccess(string response)
    {
        await using var provider = Build(DefaultHandler(response));
        var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync());
        Assert.AreEqual(ProFailure.InvalidResponse, error.Failure);
        Assert.IsFalse(error.ToString().Contains("private-server-secret", StringComparison.Ordinal));
        Assert.IsNull(error.InnerException);
    }

    [TestMethod]
    [DataRow(3001)]
    [DataRow(3002)]
    public async Task ExplicitTokenRejectionRenewsOnceAndRepeatsRead(int code)
    {
        var logins = 0; var reads = 0;
        var handler = new ScriptedHandler((request, _) => Task.FromResult(IsLogin(request)
            ? Json(JsonSerializer.Serialize(new { data = new { token = "token-" + ++logins } }))
            : ++reads == 1 ? Json(JsonSerializer.Serialize(new { errors = new[] { new { extensions = new { code = code.ToString() } } } }))
            : Json("""{"data":{"companies":[]}}""")));
        await using var provider = Build(handler);
        await provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync();
        Assert.AreEqual(2, logins); Assert.AreEqual(2, reads);
        Assert.AreEqual("token-2", handler.Requests.Last().Headers["Token"]);
    }

    [TestMethod]
    public async Task RepeatedInvalidTokenStopsAfterOneRenewal()
    {
        var handler = DefaultHandler("""{"errors":[{"extensions":{"code":"3001"}}]}""");
        await using var provider = Build(handler);
        var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync());
        Assert.AreEqual(ProFailure.InvalidToken, error.Failure);
        Assert.AreEqual(4, handler.Requests.Count);
    }

    [TestMethod]
    [DataRow(401, 2, ProFailure.InvalidToken)]
    [DataRow(403, 1, ProFailure.AuthenticationFailed)]
    [DataRow(500, 1, ProFailure.ApiUnavailable)]
    public async Task HttpErrorsRetryOnlyTokenRejection(int status, int expectedReads, ProFailure expectedFailure)
    {
        var handler = new ScriptedHandler((request, _) => Task.FromResult(IsLogin(request)
            ? Json("""{"data":{"token":"opaque-token"}}""")
            : new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent("private-server-secret") }));
        await using var provider = Build(handler);
        var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync());
        Assert.AreEqual(expectedFailure, error.Failure);
        Assert.AreEqual(expectedReads, handler.Requests.Count(request => !IsLogin(request)));
        Assert.IsFalse(error.ToString().Contains("private-server-secret", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("{\"data\":{\"token\":null}}")]
    [DataRow("{\"data\":{\"token\":\"\"}}")]
    [DataRow("{\"errors\":[{\"message\":\"synthetic-password\"}]}")]
    public async Task FailedLoginNeverQueriesCompaniesOrExposesCredentials(string response)
    {
        var handler = new ScriptedHandler((_, _) => Task.FromResult(Json(response)));
        await using var provider = Build(handler);
        var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync());
        Assert.AreEqual(1, handler.Requests.Count);
        Assert.IsFalse(error.ToString().Contains("synthetic-password", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task TokenRenewalPreservesCompanyAndGlobalCatalogDoesNotInheritItsHeader()
    {
        var companyReads = 0;
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.Contains("companies", StringComparison.Ordinal))
                return Task.FromResult(Json("""{"data":{"companies":[]}}"""));
            Assert.AreEqual("7", request.Headers["CompanyId"]);
            return Task.FromResult(++companyReads == 1
                ? Json("""{"errors":[{"extensions":{"code":"3001"}}]}""")
                : Json("""{"data":{"company":{"companyName1":"Company 7"}}}"""));
        });
        await using var provider = Build(handler);
        var session = provider.GetRequiredService<IProApiSession>();
        var company = await session.ReadCompanyAsync(new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "7"),
            (client, token, ct) => client.GetCompanyAsync(token, ct), CancellationToken.None);
        Assert.AreEqual("Company 7", company.CompanyName1);
        await session.GetCompaniesAsync(CancellationToken.None);
        Assert.IsFalse(handler.Requests.Last().Headers.ContainsKey("CompanyId"));
        Assert.AreEqual(2, companyReads);
    }

    [TestMethod]
    public async Task PermissionErrorsAreNotRetriedOrReplacedWithPropertyStoreData()
    {
        var store = CreateStore(); WriteCompany(store, "1", "Lokal sichtbar");
        var handler = DefaultHandler("""{"errors":[{"message":"private-server-secret","extensions":{"code":"2001"}}]}""");
        await using var provider = Build(handler, store);
        var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync());
        Assert.AreEqual(ProFailure.ClientKeyMissing, error.Failure);
        Assert.AreEqual(2, handler.Requests.Count);
    }

    [TestMethod]
    public async Task CallerCancellationSurvivesUpstreamTokenCancellationHandling()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new ScriptedHandler(async (_, ct) => { entered.SetResult(); await Task.Delay(Timeout.InfiniteTimeSpan, ct); return Json("{}"); });
        await using var provider = Build(handler);
        using var cancellation = new CancellationTokenSource();
        var read = provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync(cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancellation.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => read);
        Assert.AreEqual(1, handler.Requests.Count);
    }

    [TestMethod]
    public async Task CancellationDuringDataReadIsPreservedAndTransportRemainsUsable()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var handler = new ScriptedHandler(async (request, ct) =>
        {
            if (IsLogin(request)) return Json("""{"data":{"token":"opaque-token"}}""");
            if (++reads == 1) { entered.SetResult(); await Task.Delay(Timeout.InfiniteTimeSpan, ct); }
            return Json("""{"data":{"companies":[]}}""");
        });
        await using var provider = Build(handler);
        using var cancellation = new CancellationTokenSource();
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var read = directory.GetCompaniesAsync(cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancellation.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => read);
        Assert.AreEqual(0, (await directory.GetCompaniesAsync()).Length);
        Assert.AreEqual(1, handler.Requests.Count(IsLogin));
    }

    [TestMethod]
    public async Task TransportFailureIsSafeAndDoesNotPretendNoCompaniesExist()
    {
        var handler = new ScriptedHandler((_, _) => throw new HttpRequestException("private-server-secret"));
        await using var provider = Build(handler);
        var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetCompaniesAsync());
        Assert.IsFalse(error.ToString().Contains("private-server-secret", StringComparison.Ordinal));
        Assert.AreEqual(1, handler.Requests.Count);
    }

    [TestMethod]
    public async Task ParallelCompaniesAreScopedAndShareOnlySerializedTokenRenewal()
    {
        var logins = 0;
        var handler = new ScriptedHandler(async (request, ct) =>
        {
            await Task.Delay(5, ct);
            if (IsLogin(request)) { Interlocked.Increment(ref logins); return Json("""{"data":{"token":"opaque-token"}}"""); }
            var id = request.Headers["CompanyId"];
            return Json(JsonSerializer.Serialize(new { data = new { company = new { companyName1 = "Company " + id } } }));
        });
        await using var provider = Build(handler);
        var session = provider.GetRequiredService<IProApiSession>();
        var tasks = Enumerable.Range(1, 8).Select(id => session.ReadCompanyAsync(
            new CompanyKey(LexwareProductLine.Pro, "isolated-installation", id.ToString()),
            (client, token, ct) => client.GetCompanyAsync(token, ct), CancellationToken.None)).ToArray();
        var results = await Task.WhenAll(tasks);
        CollectionAssert.AreEqual(Enumerable.Range(1, 8).Select(id => "Company " + id).ToArray(), results.Select(result => result.CompanyName1).ToArray());
        Assert.AreEqual(1, logins);
        Assert.AreEqual(1, handler.MaximumConcurrent);
    }

    [TestMethod]
    public async Task ForeignProductOrInstallationIsRejectedBeforeAuthentication()
    {
        var handler = DefaultHandler("{}");
        await using var provider = Build(handler);
        var session = provider.GetRequiredService<IProApiSession>();
        foreach (var key in new[] { new CompanyKey(LexwareProductLine.FinOffice, "isolated-installation", "1"), new CompanyKey(LexwareProductLine.Pro, "other", "1") })
        {
            var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => session.ReadCompanyAsync(key,
                (client, token, ct) => client.GetCompanyAsync(token, ct), CancellationToken.None));
            Assert.AreEqual(ProFailure.ForeignCompany, error.Failure);
        }
        Assert.AreEqual(0, handler.Requests.Count);
    }

    [TestMethod]
    public async Task CachedTokenIsReusedAndRenewedAfterLocalMaximumAge()
    {
        var clock = new MutableClock(); var handler = DefaultHandler("""{"data":{"companies":[]}}""");
        await using var provider = Build(handler, clock: clock);
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        await directory.GetCompaniesAsync(); await directory.GetCompaniesAsync();
        Assert.AreEqual(1, handler.Requests.Count(IsLogin));
        clock.Now = clock.Now.AddMinutes(6);
        await directory.GetCompaniesAsync();
        Assert.AreEqual(2, handler.Requests.Count(IsLogin));
    }

    [TestMethod]
    public async Task MissingClientIdentityDoesNotAuthenticateAndConstructionDoesNoIo()
    {
        var handler = DefaultHandler("{}");
        await using var provider = Build(handler, options: new ProConnectionOptions { ApiUrl = ApiUrl });
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        Assert.AreEqual(0, handler.Requests.Count);
        var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => directory.GetCompaniesAsync());
        Assert.AreEqual(ProFailure.ConfigurationRequired, error.Failure);
        Assert.AreEqual(0, handler.Requests.Count);
    }

    [TestMethod]
    public async Task SessionDisposalAwaitsReadAndDisposesPrivateTransport()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new ScriptedHandler(async (request, _) =>
        {
            if (IsLogin(request)) return Json("""{"data":{"token":"token"}}""");
            entered.SetResult(); await finish.Task;
            return Json("""{"data":{"companies":[]}}""");
        });
        await using var provider = Build(handler);
        var session = provider.GetRequiredService<IProApiSession>();
        var read = session.GetCompaniesAsync(CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var disposal = session.DisposeAsync().AsTask();
        Assert.IsFalse(disposal.IsCompleted); Assert.IsFalse(handler.Disposed);
        finish.SetResult(); await read; await disposal;
        Assert.IsTrue(handler.Disposed);
        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => session.GetCompaniesAsync(CancellationToken.None));
    }

    [TestMethod]
    public async Task PropertyStoreRejectsMalformedJsonRatherThanDroppingACompany()
    {
        var store = CreateStore();
        File.WriteAllText(Path.Combine(store, "Company1.ps"), """<ps xmlns:ps="urn:haufe-lexware-de:ps"><Company><ps:data><value>broken-json</value></ps:data></Company></ps>""");
        var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => new ProPropertyStore().ReadNamesAsync(store, CancellationToken.None));
        Assert.AreEqual(ProFailure.PropertyStoreInvalid, error.Failure);
    }

    [TestMethod]
    public async Task MissingAndEmptyPropertyStoresDoNotInventNames()
    {
        var reader = new ProPropertyStore();
        Assert.AreEqual(0, (await reader.ReadNamesAsync(null, CancellationToken.None)).Count);
        Assert.AreEqual(0, (await reader.ReadNamesAsync(Path.Combine(_root, "missing"), CancellationToken.None)).Count);
        Assert.AreEqual(0, (await reader.ReadNamesAsync(CreateStore(), CancellationToken.None)).Count);
    }

    [TestMethod]
    [DataRow("http://localhost:9710", true)]
    [DataRow("http://127.0.0.1:9710", true)]
    [DataRow("http://[::1]:9710", true)]
    [DataRow("http://service.example.invalid:9710", false)]
    [DataRow("http://192.0.2.1:9710", false)]
    [DataRow("https://service.example.invalid:9443", true)]
    public void ResolverAndConnectionFactoryRequireTlsOffLoopback(string endpoint, bool allowed)
    {
        var install = Directory.CreateDirectory(Path.Combine(_root, "service"));
        File.WriteAllText(Path.Combine(install.FullName, "appsettings.json"), System.Text.Json.JsonSerializer.Serialize(new { Urls = endpoint }));
        var source = new ProInstallationSource(new FakeRegistry(new(null, install.FullName, null)), new());
        var handler = DefaultHandler("{}");
        var factory = new ProApiConnectionFactory(Credentials, new HandlerFactory(handler));
        var url = new Uri(endpoint);
        if (allowed)
        {
            Assert.AreEqual(url, source.Detect().ApiUrl);
            using var connection = factory.Create(source.Detect());
            using var transport = (SocketsHttpHandler)new ProHttpHandlerFactory().Create(url);
            Assert.IsFalse(transport.AllowAutoRedirect);
            Assert.AreEqual(url.Scheme == Uri.UriSchemeHttps, transport.UseProxy);
        }
        else
        {
            Assert.AreEqual(ProFailure.InsecureTransport, Assert.ThrowsExactly<ProAdapterException>(() => source.Detect()).Failure);
            Assert.AreEqual(ProFailure.InsecureTransport,
                Assert.ThrowsExactly<ProAdapterException>(() => factory.Create(new("synthetic", url, null))).Failure);
        }
        Assert.IsEmpty(handler.Requests);
    }

    [TestMethod]
    public void RegistryInstallPathPrecedesProgramPathAndIdentityIgnoresCompanyNames()
    {
        var install = Path.Combine(_root, "install"); var program = Path.Combine(_root, "program");
        Directory.CreateDirectory(install); Directory.CreateDirectory(program);
        File.WriteAllText(Path.Combine(install, "appsettings.json"), """{"Urls":"http://localhost:9710;https://localhost:9711"}""");
        File.WriteAllText(Path.Combine(program, "appsettings.json"), """{"Urls":"http://localhost:9999"}""");
        var registry = new FakeRegistry(new ProRegistryPaths(_root, install, program));
        var detected = new ProInstallationSource(registry, new ProConnectionOptions()).Detect();
        Assert.AreEqual("http://localhost:9710/", detected.ApiUrl.AbsoluteUri);
        Assert.AreEqual(Path.Combine(_root, "PropertyStore"), detected.PropertyStorePath);
        Assert.AreEqual(detected.Id, new ProInstallationSource(registry, new ProConnectionOptions { ApiUrl = new Uri("http://127.0.0.1:9710/") }).Detect().Id);
        Assert.AreEqual(detected.Id, new ProInstallationSource(registry, new ProConnectionOptions { ApiUrl = new Uri("http://localhost:9711/") }).Detect().Id);
        File.WriteAllText(Path.Combine(install, "appsettings.json"), "invalid-json");
        Assert.AreEqual("http://localhost:9999/", new ProInstallationSource(registry, new()).Detect().ApiUrl.AbsoluteUri);
    }

    [TestMethod]
    public void MissingServiceConfigUsesSharedResolverLocalhostFallback()
    {
        var detected = new ProInstallationSource(new FakeRegistry(new(null, null, null)), new ProConnectionOptions()).Detect();
        Assert.AreEqual("http://localhost:9710/", detected.ApiUrl.AbsoluteUri);
    }

    [TestMethod]
    public void SharedUrlResolverStillTriesProgramDirectoryWhenInstallRegistryReadFails()
    {
        var program = Path.Combine(_root, "program-only"); Directory.CreateDirectory(program);
        File.WriteAllText(Path.Combine(program, "appsettings.json"), """{"Urls":"https://service.example.invalid:9443;http://localhost:9710"}""");
        var found = new ProInstallationSource(new PartialRegistry(program), new()).Detect();
        Assert.AreEqual("https://service.example.invalid:9443/", found.ApiUrl.AbsoluteUri);
    }
    private sealed class PartialRegistry(string program) : IProRegistry
    {
        public ProRegistryPaths ReadPaths() => throw new InvalidOperationException();
        public string? ReadApiInstallationDirectory() => throw new UnauthorizedAccessException();
        public string? ReadApiProgramDirectory() => program;
        public string? ReadDataDirectory() => null;
    }

    private const string PartyCustomer = """
        {"id":1,"number":"00042","matchcode":"fallback","inactive":1,"modifiedDate":"2026-11-06T12:00:00",
         "invoiceAddress":{"company":"Kunde Ä","email":"customer@example.invalid"},"shippingAddress":null,"additionalAddresses":[],
         "contactPersons":[{"id":7,"firstName":"Ada","lastName":"Kundenkontakt","email1":"ada@example.invalid"}]}
        """;
    private const string PartySupplier = """
        {"id":1,"number":"00042","invoiceAddress":{"firstName":"Ben","lastName":"Lieferant"},"shippingAddress":null,"orderAddress":null,
         "contactPersons":[{"id":7,"firstName":"Ben","lastName":"Lieferantenkontakt","email1":"ben@example.invalid"}]}
        """;

    [TestMethod]
    [DataRow(PartyKind.Customer)]
    [DataRow(PartyKind.Supplier)]
    public async Task PartyReadsOmitOnlyOptionalFieldsRejectedByTheServer(PartyKind kind)
    {
        var customer = kind == PartyKind.Customer;
        var type = customer ? "CustomerData" : "SupplierData";
        var partner = customer ? PartyCustomer.Replace("\"inactive\":1,", "", StringComparison.Ordinal) : PartySupplier;
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.Contains(" inactive ", StringComparison.Ordinal))
            {
                var errors = new List<object> { new { extensions = new { type, field = "inactive", responseName = "inactive" } } };
                if (customer) errors.Add(new { extensions = new { type = "AddressData", field = "businessPartnerId", responseName = "businessPartnerId" } });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                    { Content = new StringContent(JsonSerializer.Serialize(new { errors }), Encoding.UTF8, "application/json") });
            }
            Assert.IsFalse(request.Query.Contains("businessPartnerId", StringComparison.Ordinal));
            Assert.IsTrue(request.Query.Contains("contactPersons", StringComparison.Ordinal));
            var body = request.Query.Contains("parties:", StringComparison.Ordinal)
                ? "{\"data\":{\"parties\":[" + partner + "]}}" : "{\"data\":{\"party\":" + partner + "}}";
            return Task.FromResult(Json(body));
        });
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1");
        var listed = (await directory.GetPartiesAsync(new PartyQuery(company, new PageRequest(), Kind: kind))).Page.Items.Single();
        var detail = await directory.GetPartyAsync(listed.Key);
        Assert.AreEqual("00042", detail?.Number);
        Assert.AreEqual(listed.Key, detail?.Key);
        Assert.HasCount(3, handler.Requests.Where(request => !IsLogin(request)).ToArray());
    }

    [TestMethod]
    public async Task PartySnapshotsKeepNativeIdsRolesOwnersAndSourcesSeparate()
    {
        var handler = PartyHandler();
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1");
        var page = await directory.GetPartiesAsync(new PartyQuery(company, new PageRequest()));
        Assert.AreEqual(company, page.Company);
        Assert.HasCount(4, page.Page.Items);
        Assert.IsFalse(page.Page.HasMore);
        Assert.HasCount(4, page.Page.Items.Select(party => party.Key).Distinct().ToArray());
        var customer = page.Page.Items.Single(party => party.Key.Kind == PartyKind.Customer);
        Assert.AreEqual("1", customer.Key.ExternalId);
        Assert.AreEqual("00042", customer.Number);
        Assert.AreEqual(new SourceRecord("fk_kunde", "1"), customer.Source);
        Assert.AreEqual("Kunde Ä", customer.DisplayName);
        Assert.IsTrue(customer.IsInactive);
        Assert.IsNull(customer.SourceUpdatedAtUtc);
        var supplier = page.Page.Items.Single(party => party.Key.Kind == PartyKind.Supplier);
        Assert.AreEqual(new SourceRecord("fk_lieferant", "1"), supplier.Source);
        Assert.AreEqual("Ben Lieferant", supplier.DisplayName);
        foreach (var contact in page.Page.Items.Where(party => party.Key.OwnerExternalId is not null))
        {
            Assert.AreEqual("7", contact.Key.ExternalId);
            Assert.AreEqual("1", contact.Key.OwnerExternalId);
            Assert.AreEqual(new SourceRecord("fk_kontaktperson", "7"), contact.Source);
        }
        Assert.IsTrue(handler.Requests.Where(request => !IsLogin(request)).All(request => request.Headers["CompanyId"] == "1"));
        Assert.IsFalse(handler.Requests.Any(request => request.Query.Contains("bankAccount", StringComparison.Ordinal)));
    }

    [TestMethod]
    [DataRow(PartyKind.Customer)]
    [DataRow(PartyKind.Supplier)]
    [DataRow(PartyKind.CustomerContact)]
    [DataRow(PartyKind.SupplierContact)]
    public async Task PartyKindQueriesReadOnlyTheRequiredOwnerRole(PartyKind kind)
    {
        var handler = PartyHandler();
        await using var provider = Build(handler);
        var page = await provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(new PartyQuery(
            new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "2"), new PageRequest(), Kind: kind));
        Assert.HasCount(1, page.Page.Items);
        Assert.AreEqual(kind, page.Page.Items[0].Key.Kind);
        Assert.HasCount(1, handler.Requests.Where(request => !IsLogin(request)).ToArray());
    }

    [TestMethod]
    public async Task PartySearchFindsContactsBeyondTheFirstUnfilteredPageAndPagingIsStable()
    {
        await using var provider = Build(PartyHandler());
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1");
        var first = await directory.GetPartiesAsync(new PartyQuery(company, new PageRequest(limit: 1)));
        var second = await directory.GetPartiesAsync(new PartyQuery(company, new PageRequest(offset: 1, limit: 1)));
        Assert.IsTrue(first.Page.HasMore);
        Assert.AreEqual(PartyKind.Customer, first.Page.Items.Single().Key.Kind);
        Assert.AreEqual(PartyKind.Supplier, second.Page.Items.Single().Key.Kind);
        var found = await directory.GetPartiesAsync(new PartyQuery(company, new PageRequest(limit: 1), "BEN@EXAMPLE.INVALID"));
        Assert.AreEqual(PartyKind.SupplierContact, found.Page.Items.Single().Key.Kind);
        Assert.IsFalse(found.Page.HasMore);
    }

    [TestMethod]
    public async Task PartyDetailsResolveAnExactContactOwnerAndConfirmedNotFound()
    {
        await using var provider = Build(PartyHandler());
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1");
        var key = new PartyKey(company, PartyKind.SupplierContact, "7", "1");
        Assert.AreEqual(key, (await directory.GetPartyAsync(key))!.Key);
        Assert.IsNull(await directory.GetPartyAsync(new PartyKey(company, PartyKind.SupplierContact, "8", "1")));
        Assert.IsNull(await directory.GetPartyAsync(new PartyKey(company, PartyKind.Customer, "99")));
        await Assert.ThrowsExactlyAsync<ProAdapterException>(() => directory.GetPartyAsync(new PartyKey(company, PartyKind.Customer, "01")));
    }

    [TestMethod]
    public async Task TheSameContactIdOnDifferentCustomersKeepsBothOwnerKeys()
    {
        var second = PartyCustomer.Replace("\"id\":1,", "\"id\":2,", StringComparison.Ordinal);
        await using var provider = Build(DefaultHandler("{\"data\":{\"parties\":[" + second + "," + PartyCustomer + "]}}"));
        var page = await provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(new PartyQuery(
            new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1"), new PageRequest(), Kind: PartyKind.CustomerContact));
        Assert.HasCount(2, page.Page.Items);
        CollectionAssert.AreEqual(new[] { "1", "2" }, page.Page.Items.Select(party => party.Key.OwnerExternalId).ToArray());
        Assert.IsTrue(page.Page.Items.All(party => party.Key.ExternalId == "7"));
        Assert.AreNotEqual(page.Page.Items[0].Key, page.Page.Items[1].Key);
    }

    [TestMethod]
    [DataRow("{\"data\":{}}")]
    [DataRow("{\"data\":{\"parties\":null}}")]
    [DataRow("{\"data\":{\"parties\":[{\"id\":1,\"number\":\"0001\",\"invoiceAddress\":null,\"shippingAddress\":null,\"additionalAddresses\":[]}]}}")]
    [DataRow("{\"data\":{\"parties\":[{\"id\":0,\"number\":\"0001\",\"invoiceAddress\":null,\"shippingAddress\":null,\"additionalAddresses\":[],\"contactPersons\":[]}]}}")]
    [DataRow("{\"data\":{\"parties\":[{\"id\":1,\"number\":null,\"invoiceAddress\":null,\"shippingAddress\":null,\"additionalAddresses\":[],\"contactPersons\":[]}]}}")]
    [DataRow("{\"data\":{\"parties\":[{\"id\":1,\"number\":\"1\",\"invoiceAddress\":null,\"shippingAddress\":null,\"additionalAddresses\":[],\"contactPersons\":[{\"id\":0}]}]}}")]
    [DataRow("{\"data\":{\"parties\":[null]}}")]
    [DataRow("{\"data\":{\"parties\":[]},\"errors\":[{\"message\":\"private-source-value\"}]}")]
    public async Task IncompletePartyResponsesNeverBecomeSuccessfulEmptySnapshots(string response)
    {
        await using var provider = Build(DefaultHandler(response));
        var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(
            new PartyQuery(new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1"), new PageRequest(), Kind: PartyKind.Customer)));
        Assert.AreEqual(ProFailure.InvalidResponse, error.Failure);
        Assert.DoesNotContain("private-source-value", error.ToString());
    }

    [TestMethod]
    public async Task DuplicatePartyOrContactIdsCannotBeSilentlyMerged()
    {
        foreach (var records in new[] { PartyCustomer + "," + PartyCustomer,
            PartyCustomer.Replace("\"id\":7,\"firstName\":\"Ada\",\"lastName\":\"Kundenkontakt\",\"email1\":\"ada@example.invalid\"",
                "\"id\":7},{\"id\":7", StringComparison.Ordinal) })
        {
            await using var provider = Build(DefaultHandler("{\"data\":{\"parties\":[" + records + "]}}"));
            await Assert.ThrowsExactlyAsync<ProAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(
                new PartyQuery(new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1"), new PageRequest(), Kind: PartyKind.Customer)));
        }
    }

    [TestMethod]
    public async Task EmptyPartyListIsSuccessButMissingDetailFieldIsAnError()
    {
        await using (var provider = Build(DefaultHandler("""{"data":{"parties":[]}}""")))
        {
            var page = await provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(new PartyQuery(
                new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1"), new PageRequest(), Kind: PartyKind.Customer));
            Assert.IsEmpty(page.Page.Items);
            Assert.IsFalse(page.Page.HasMore);
        }
        await using var invalid = Build(DefaultHandler("""{"data":{}}"""));
        await Assert.ThrowsExactlyAsync<ProAdapterException>(() => invalid.GetRequiredService<IBusinessDirectory>()
            .GetPartyAsync(new PartyKey(new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1"), PartyKind.Customer, "1")));
    }

    [TestMethod]
    public async Task PartyReadsObserveCancellationAndCannotCrossProductOrInstallation()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new ScriptedHandler(async (request, token) =>
        {
            if (IsLogin(request)) return Json("""{"data":{"token":"opaque-token"}}""");
            entered.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        });
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        foreach (var company in new[] { new CompanyKey(LexwareProductLine.FinOffice, "isolated-installation", "1"), new CompanyKey(LexwareProductLine.Pro, "foreign", "1") })
            await Assert.ThrowsExactlyAsync<ProAdapterException>(() => directory.GetPartiesAsync(new PartyQuery(company, new PageRequest())));
        Assert.IsEmpty(handler.Requests);
        using var cancellation = new CancellationTokenSource();
        var read = directory.GetPartiesAsync(new PartyQuery(new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1"), new PageRequest()), cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => read);
    }

    [TestMethod]
    public async Task SwitchingDuringAnApiReadDropsTheOldResultAndLoadsTheNewCompanyScope()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new ScriptedHandler(async (request, _) =>
        {
            if (IsLogin(request)) return Json("""{"data":{"token":"opaque-token"}}""");
            var company = request.Headers["CompanyId"];
            if (company == "1")
            {
                entered.TrySetResult();
                await release.Task; // Deliberately ignore HTTP cancellation.
            }
            return Json("{\"data\":{\"parties\":[" + PartyCustomer.Replace("Kunde Ä", "Company " + company, StringComparison.Ordinal) + "]}}");
        });
        await using var provider = Build(handler);
        await using var context = new CompanyContext();
        var first = new Company(new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1"), "First");
        await context.SelectAsync(first);
        using var old = ((ICompanyContext)context).BeginOperation();
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        Task<PartyPage> Read(CompanyKey company, CancellationToken token) =>
            directory.GetPartiesAsync(new PartyQuery(company, new PageRequest(), Kind: PartyKind.Customer), token);
        PartyPage? bound = null;
        var oldRead = old.LoadAndPublishAsync(new InlineUiDispatcher(), Read, _ => Assert.Fail("Stale party data."), _ => Assert.Fail("Stale error view."));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Task<bool>? currentRead = null;
        var second = first with { Key = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "2") };
        await context.SelectAsync(second);
        using var current = ((ICompanyContext)context).BeginOperation();
        try
        {
            currentRead = current.LoadAndPublishAsync(new InlineUiDispatcher(), Read, page => bound = page);
            Assert.IsFalse(oldRead.IsCompleted);
            Assert.IsFalse(currentRead.IsCompleted);
        }
        finally { release.TrySetResult(); }

        await Assert.ThrowsAsync<OperationCanceledException>(() => oldRead);
        Assert.IsTrue(await currentRead!);
        Assert.AreEqual(second.Key, bound!.Company);
        Assert.AreEqual("Company 2", bound.Page.Items.Single().DisplayName);
        Assert.AreEqual(1, handler.MaximumConcurrent);
    }

    private const string AddressCustomer = """
        {"id":1,"number":"00042","invoiceAddress":{"company":"Kunde","street":"Hauptstraße","houseNumber":"3a",
          "extension":"Haus B, 2. OG","postalcode":"01234","city":"Dresden","country":"Deutschland",
          "telephone":" +49 (0)351 / 12-34 ","telephone2":"0351/44","telephone3":" ","cellphone":"0170 123 45","fax":"0351/99"},
         "shippingAddress":{"street":"Lieferweg","houseNumber":"5","postalcode":"00123","country":"de","telephone":"0351/55"},
         "additionalAddresses":[{"id":101,"businessPartnerId":1,"company":"Lager","country":"AT","telephone":"0043 1 234","cellphone":"0043 1 234"}],
         "contactPersons":[{"id":7,"firstName":"Ada","phone1":"030/1","phone2":"030/2","mobil":"0171-1","fax":"030/9",
           "additionalAddressId":101,"contactPersonAddressType":"ADDITIONAL_ADDRESS"}]}
        """;

    [TestMethod]
    public async Task CustomerAddressesKeepOriginalNumbersPostalFieldsAndExactSourceLocations()
    {
        await using var provider = Build(AddressHandler(AddressCustomer));
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1");
        var page = await directory.GetPartiesAsync(new PartyQuery(company, new PageRequest(), Kind: PartyKind.Customer));
        var customer = page.Page.Items.Single();
        Assert.HasCount(3, customer.Addresses);
        var billing = customer.Addresses.Single(address => address.Kind == AddressKind.Billing);
        Assert.AreEqual("Hauptstraße", billing.Street);
        Assert.AreEqual("3a", billing.HouseNumber);
        Assert.AreEqual("Haus B, 2. OG", billing.AddressLine2);
        Assert.AreEqual("01234", billing.PostalCode);
        Assert.AreEqual("Deutschland", billing.Country);
        Assert.IsNull(billing.CountryCode);
        Assert.AreEqual(new SourceField("fk_kunde", "1", "invoiceAddress"), billing.Source);
        Assert.HasCount(4, billing.Phones);
        Assert.AreEqual(" +49 (0)351 / 12-34 ", billing.Phones[0].OriginalValue);
        Assert.AreEqual(new SourceField("fk_kunde", "1", "invoiceAddress.telephone"), billing.Phones[0].Source);
        Assert.AreEqual(PhoneKind.Mobile, billing.Phones[2].Kind);
        Assert.IsTrue(billing.Phones.All(phone => phone.E164 is null && phone.Extension is null));
        var shipping = customer.Addresses.Single(address => address.Kind == AddressKind.Shipping);
        Assert.AreEqual("00123", shipping.PostalCode);
        Assert.AreEqual("DE", shipping.CountryCode);
        Assert.AreEqual("de", shipping.Country);
        var additional = customer.Addresses.Single(address => address.Kind == AddressKind.Additional);
        Assert.AreEqual("101", additional.ExternalId);
        Assert.AreEqual(new SourceField("fk_anschrift", "101", "additionalAddresses"), additional.Source);
        Assert.HasCount(2, additional.Phones);
        Assert.AreEqual(additional.Phones[0].OriginalValue, additional.Phones[1].OriginalValue);
        Assert.AreNotEqual(additional.Phones[0].Source, additional.Phones[1].Source);
        Assert.IsEmpty(customer.Phones);
        var detail = await directory.GetPartyAsync(customer.Key);
        Assert.AreEqual(billing.Source, detail!.Addresses[0].Source);
        Assert.AreEqual(billing.Phones[0], detail.Addresses[0].Phones[0]);
    }

    [TestMethod]
    public async Task ContactsKeepTheirOwnNumbersAndOnlyExplicitlyReferencedPostalAddresses()
    {
        await using var provider = Build(AddressHandler(AddressCustomer));
        var contact = (await provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(new PartyQuery(
            new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1"), new PageRequest(), Kind: PartyKind.CustomerContact))).Page.Items.Single();
        Assert.HasCount(4, contact.Phones);
        Assert.AreEqual(new SourceField("fk_kontaktperson", "7", "mobil"), contact.Phones.Single(phone => phone.Kind == PhoneKind.Mobile).Source);
        Assert.AreEqual("0171-1", contact.Phones.Single(phone => phone.Kind == PhoneKind.Mobile).OriginalValue);
        var address = contact.Addresses.Single();
        Assert.AreEqual(AddressKind.Contact, address.Kind);
        Assert.AreEqual("101", address.ExternalId);
        Assert.IsEmpty(address.Phones);
        Assert.AreEqual("Lager", address.CompanyName);
        var found = await provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(new PartyQuery(
            contact.Key.Company, new PageRequest(), "01711", PartyKind.CustomerContact));
        Assert.AreEqual(contact.Key, found.Page.Items.Single().Key);
    }

    [TestMethod]
    public async Task SupplierOrderAddressIsAnAdditionalLocationAndAbsentShippingDoesNotBecomeAPhantomAddress()
    {
        const string supplier = """
            {"id":1,"number":"00042","invoiceAddress":{"company":"Lieferant","telephone":"040/1"},
             "shippingAddress":{"exists":false,"telephone":"must-not-be-used"},
             "orderAddress":{"street":"Bestellweg","telephone2":"040/2"},"contactPersons":[]}
            """;
        var handler = AddressHandler(supplier);
        await using var provider = Build(handler);
        var party = (await provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(new PartyQuery(
            new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1"), new PageRequest(), Kind: PartyKind.Supplier))).Page.Items.Single();
        Assert.HasCount(2, party.Addresses);
        var order = party.Addresses.Single(address => address.Kind == AddressKind.Additional);
        Assert.AreEqual(new SourceField("fk_lieferant", "1", "orderAddress"), order.Source);
        Assert.AreEqual("040/2", order.Phones.Single().OriginalValue);
        Assert.IsFalse(party.Addresses.SelectMany(address => address.Phones).Any(phone => phone.OriginalValue == "must-not-be-used"));
        var query = handler.Requests.Last().Query;
        Assert.IsFalse(query.Contains("cellphone", StringComparison.Ordinal));
        Assert.IsFalse(query.Contains("additionalAddresses {", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("foreign-owner")]
    [DataRow("missing-id")]
    [DataRow("duplicate")]
    [DataRow("null-list")]
    [DataRow("missing-field")]
    [DataRow("unknown-contact-address")]
    public async Task InvalidAddressOwnershipOrIncompleteCollectionsFailInsteadOfDroppingData(string fault)
    {
        var record = fault switch
        {
            "foreign-owner" => AddressCustomer.Replace("\"businessPartnerId\":1", "\"businessPartnerId\":2", StringComparison.Ordinal),
            "missing-id" => AddressCustomer.Replace("\"id\":101,", "\"id\":0,", StringComparison.Ordinal),
            "duplicate" => AddressCustomer.Replace("\"additionalAddresses\":[", "\"additionalAddresses\":[{\"id\":101},", StringComparison.Ordinal),
            "null-list" => PartyCustomer.Replace("\"additionalAddresses\":[]", "\"additionalAddresses\":null", StringComparison.Ordinal),
            "missing-field" => PartyCustomer.Replace("\"additionalAddresses\":[],", "", StringComparison.Ordinal),
            _ => AddressCustomer.Replace("\"additionalAddressId\":101", "\"additionalAddressId\":999", StringComparison.Ordinal)
        };
        await using var provider = Build(AddressHandler(record));
        var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() => provider.GetRequiredService<IBusinessDirectory>().GetPartiesAsync(
            new PartyQuery(new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "1"), new PageRequest())));
        Assert.AreEqual(ProFailure.InvalidResponse, error.Failure);
    }

    [TestMethod]
    [DataRow(PartyKind.Customer, "customerNumber", "AUFTRAGSBESTAETIGUNG")]
    [DataRow(PartyKind.Supplier, "supplierNumber", "BESTELLUNG")]
    public async Task PartyOrdersReadScopedPagesAndKeepAssociatedPositions(PartyKind role, string field, string type)
    {
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.Contains("party:", StringComparison.Ordinal))
                return Task.FromResult(Json("{\"data\":{\"party\":" + (role == PartyKind.Customer ? PartyCustomer : PartySupplier) + "}}"));
            var first = request.Query.Contains("skip: 0", StringComparison.Ordinal);
            var result = $$"""
                {"data":{"ordersWithOffsetPaging":{"items":[{"id":{{(first ? 12 : 13)}},"orderNumber":"Beleg-{{(first ? 12 : 13)}}",
                  "orderType":"{{type}}","{{field}}":"00042","entryDate":"2026-11-06T12:00:00","stateCanceled":{{(first ? 0 : 1)}},
                  "stateDelivered":1,"sumGrossTotal":11.90,"currency":978,
                  "positions":[{"orderLinePositionNumber":"0001","itemId":4,"itemNumber":"A-1","itemName":"Stift","itemUnit":"Stück","quantity":2.5,"sumPrice":4,"sumNet":10}]}],
                  "pageInfo":{"hasNextPage":{{(first ? "true" : "false")}} } } } }
                """;
            return Task.FromResult(Json(result));
        });
        await using var provider = Build(handler);
        var source = (IPartyOrderSource)provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "7");
        var orders = await source.ReadOrdersAsync(new(company, role, "1"), new(2026, 11, 6), new(2026, 12, 1), default);
        var order = orders.Single();
        Assert.AreEqual("Beleg-12", order.Number);
        Assert.AreEqual("Geliefert", order.Status);
        Assert.AreEqual(11.90m, order.GrossTotal);
        Assert.AreEqual(978, order.CurrencyNumber);
        Assert.AreEqual(new PartyOrderPosition("0001", 4, "A-1", "Stift", "Stück", 2.5m)
            { UnitPrice = 4m, NetLineTotal = 10m }, order.Positions.Single());
        var requests = handler.Requests.Where(request => request.Query.Contains("ordersWithOffsetPaging", StringComparison.Ordinal)).ToArray();
        Assert.HasCount(2, requests);
        Assert.IsTrue(requests.All(request => request.Headers["CompanyId"] == "7" &&
            request.Query.Contains(field + ": { eq: \"00042\" }", StringComparison.Ordinal) &&
            request.Query.Contains("orderType: { eq: " + type + " }", StringComparison.Ordinal) &&
            request.Query.Contains("entryDate: { gte: \"2026-11-06T00:00:00.0000000\", lt: \"2026-12-01T00:00:00.0000000\" }", StringComparison.Ordinal)));
        StringAssert.Contains(requests[1].Query, "skip: 1");
    }

    [TestMethod]
    public async Task PartyOrdersRejectAnOrderFromAnotherPartnerEvenIfTheApiReturnsIt()
    {
        var handler = new ScriptedHandler((request, _) => Task.FromResult(IsLogin(request)
            ? Json("""{"data":{"token":"opaque-token"}}""")
            : request.Query.Contains("party:", StringComparison.Ordinal) ? Json("{\"data\":{\"party\":" + PartyCustomer + "}}")
            : Json("""
                {"data":{"ordersWithOffsetPaging":{"items":[{"id":12,"orderNumber":"fremd","orderType":"AUFTRAGSBESTAETIGUNG",
                "customerNumber":"42","entryDate":"2026-11-06","positions":[]}],"pageInfo":{"hasNextPage":false}}}}
                """)));
        await using var provider = Build(handler);
        var source = (IPartyOrderSource)provider.GetRequiredService<IBusinessDirectory>();
        var party = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "7"), PartyKind.Customer, "1");
        var error = await Assert.ThrowsExactlyAsync<ProAdapterException>(() =>
            source.ReadOrdersAsync(party, new(2026, 11, 1), new(2026, 12, 1), default));
        Assert.AreEqual(ProFailure.InvalidResponse, error.Failure);
    }

    [TestMethod]
    public async Task PhaseFiveFixturesMatchDocumentedQuarterTotals()
    {
        object[] invoices =
        [
            Invoice(1, "R-101", "2026-01-10", 100, 119, 0, "A", days: 21, paidOn: "2026-01-29", predecessor: 7),
            Invoice(2, "R-102", "2026-02-05", 200, 238, 0, "A", days: 15, paidOn: "2026-02-28"),
            Invoice(3, "R-103", "2026-03-10", 300, 357, 197.50m, "B", days: 10, received: 100, successor: 6),
            Invoice(4, "R-104", "2026-03-25", 50, 59.50m, 59.50m, "A"),
            Invoice(5, "R-105", "2026-03-25", 100, 119, 119, "A", days: 14)
        ];
        var credit = Invoice(6, "G-103", "2026-03-15", 50, 59.50m, 0, "B", type: "GUTSCHRIFT", predecessor: 3);
        var order = Invoice(7, "A-101", "2026-01-05", 100, 119, 0, "A", type: "AUFTRAGSBESTAETIGUNG", successor: 1);
        var canceled = Invoice(8, "S-101", "2026-03-16", 80, 95.20m, 0, "A", issued: false, canceled: true);
        var usd = Invoice(9, "W-101", "2026-03-20", 50, 50, 50, "A", type: "ABSCHLAGSRECHNUNG", currency: 840);
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.Contains("party:", StringComparison.Ordinal))
                return Task.FromResult(Json("{\"data\":{\"party\":" + PartyCustomer + "}}"));
            if (request.Query.Contains("query PartyProjects", StringComparison.Ordinal))
                return Task.FromResult(Json("""
                    {"data":{"projects":[{"id":1,"projectNumber":"P-01","customerNumber":"00042","completed":1},
                        {"id":2,"projectNumber":"P-02","customerNumber":"00042","completed":0},
                        {"id":3,"projectNumber":"P-03","customerNumber":"00042","completed":null}]}}
                    """));
            object[] items = request.Query switch
            {
                var query when query.Contains("query PartyRevenueTrend", StringComparison.Ordinal) => [.. invoices, credit, order, canceled],
                var query when query.Contains("query PartyArticleRevenue", StringComparison.Ordinal) => [.. invoices, credit, canceled],
                var query when query.Contains("query PartyPaymentBehavior", StringComparison.Ordinal) => [.. invoices, canceled, usd],
                var query when query.Contains("query PartyOpenItems", StringComparison.Ordinal) => [.. invoices.Skip(2), canceled, usd],
                _ => throw new InvalidOperationException("Unexpected fixture query: " + request.Query)
            };
            return Task.FromResult(Json(JsonSerializer.Serialize(new
            {
                data = new { ordersWithOffsetPaging = new { items, pageInfo = new { hasNextPage = false } } }
            })));
        });
        await using var provider = Build(handler);
        var directory = provider.GetRequiredService<IBusinessDirectory>();
        var party = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "7"), PartyKind.Customer, "1");
        var from = new DateOnly(2026, 1, 1);
        var today = new DateOnly(2026, 3, 31);
        var before = today.AddDays(1);

        var balances = await ((IPartyOpenItemSource)directory).ReadOpenItemsAsync(party, today, default);
        Assert.IsTrue(balances.IsComplete);
        var euro = balances.Items.Where(row => row.CurrencyNumber == 978).ToDictionary(row => row.Number);
        CollectionAssert.AreEquivalent(new[] { "R-103", "R-104", "R-105" }, euro.Keys.ToArray());
        Assert.AreEqual(376m, euro.Values.Sum(row => row.RemainingAmount));
        Assert.AreEqual(197.50m, euro["R-103"].RemainingAmount);
        Assert.AreEqual(11, today.DayNumber - euro["R-103"].DueDate!.Value.DayNumber);
        Assert.AreEqual(59.50m, euro["R-104"].RemainingAmount);
        Assert.IsNull(euro["R-104"].DueDate);
        Assert.AreEqual(new DateOnly(2026, 4, 8), euro["R-105"].DueDate);
        Assert.IsTrue(euro["R-105"].IsDueDateCalculated);
        Assert.AreEqual(50m, balances.Items.Single(row => row.CurrencyNumber == 840).RemainingAmount);

        var payments = await ((IPartyPaymentBehaviorSource)directory).ReadPaymentBehaviorAsync(party, today, default);
        var delays = payments.Items.OrderBy(row => row.Number).Select(row => row.DeviationDays).OfType<int>().ToArray();
        CollectionAssert.AreEqual(new[] { -2, 8 }, delays);
        Assert.AreEqual(3d, delays.Average());
        Assert.AreEqual(3m, (delays[0] + delays[1]) / 2m);
        Assert.AreEqual(0.5m, (decimal)delays.Count(days => days <= 0) / delays.Length);
        Assert.AreEqual(PartyPaymentState.PartiallyPaid, payments.Items.Single(row => row.Number == "R-103").State);

        var trend = await ((IPartyRevenueTrendSource)directory).ReadRevenueTrendAsync(party, from, before, default);
        var sales = trend.Documents.Where(row => row.Series == PartyRevenueSeries.Sales).ToArray();
        CollectionAssert.AreEqual(new decimal?[] { 100, 200, 400 }, sales.GroupBy(row => row.DocumentDate.Month)
            .OrderBy(month => month.Key).Select(month => month.Sum(row => row.NetAmount)).ToArray());
        CollectionAssert.AreEquivalent(new[] { "R-103", "G-103", "R-104", "R-105" },
            sales.Where(row => row.DocumentDate.Month == 3).Select(row => row.Number).ToArray());
        Assert.AreEqual(700m, sales.Sum(row => row.NetAmount));
        Assert.AreEqual(833m, sales.Sum(row => row.GrossAmount));
        Assert.AreEqual(-50m, sales.Single(row => row.Number == "G-103").NetAmount);
        Assert.AreEqual(("A-101", (decimal?)100), trend.Documents.Where(row => row.Series == PartyRevenueSeries.Orders)
            .Select(row => (row.Number, row.NetAmount)).Single());
        Assert.AreEqual(376m, trend.Documents.Where(row => row.Series == PartyRevenueSeries.OpenBalances
            && row.CurrencyNumber == 978).Sum(row => row.GrossAmount));

        var articles = await ((IPartyArticleRevenueSource)directory).ReadArticleRevenueAsync(party, from, before, default);
        Assert.IsTrue(articles.IsComplete);
        CollectionAssert.AreEqual(new[] { ("A", 450m), ("B", 250m) },
            articles.Items.Select(row => (row.ArticleNumber, row.NetAmount)).ToArray());
        var projects = await ((IPartyProjectSource)directory).ReadProjectsAsync(party, today, default);
        CollectionAssert.AreEqual(new bool?[] { true, false, null }, projects.Items.Select(row => row.Completed).ToArray());

        static object Invoice(int id, string number, string date, decimal net, decimal gross, decimal rest, string article,
            int? days = null, string? paidOn = null, decimal received = 0, bool issued = true, bool canceled = false,
            string type = "RECHNUNG", int currency = 978, int? predecessor = null, int? successor = null) => new
        {
            id, orderNumber = number, orderType = type, entryDate = date, customerNumber = "00042", currency,
            statePrinted = issued ? 1 : 0, stateCanceled = canceled ? 1 : 0, statePayed = paidOn is null ? 0 : 1,
            paymentDate = paidOn, paymentTermDaysOfGrace = days, sumPartPaymentReceivable = rest,
            sumPartPaymentReceived = received, sumGrossTotal = gross, sumTaxTotal = gross - net,
            linkCarriedOnFrom = predecessor, linkCarriedOnTo = successor,
            positions = new[] { new { itemNumber = article, orderLineType = "STAMM", quantity = 1,
                sumNetAfterDiscount = net, sumGrossAfterDiscount = gross } }
        };
    }

    [TestMethod]
    public async Task RevenueTrendKeepsOrdersBalancesAndVerifiedInvoiceCorrectionsSeparate()
    {
        var handler = new ScriptedHandler((request, _) => Task.FromResult(Json(IsLogin(request)
            ? """{"data":{"token":"opaque-token"}}"""
            : request.Query.Contains("party:", StringComparison.Ordinal) ? "{\"data\":{\"party\":" + PartyCustomer + "}}"
            : request.Query.Contains("query PartyOpenItems", StringComparison.Ordinal) ? """
                {"data":{"ordersWithOffsetPaging":{"items":[
                    {"id":2,"orderNumber":"R-2","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-10",
                    "statePrinted":1,"currency":978,"sumPartPaymentReceivable":197.50,"paymentTermDaysOfGrace":30},
                    {"id":9,"orderNumber":"ALT","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2025-03-10",
                    "statePrinted":1,"currency":978,"sumPartPaymentReceivable":40,"paymentTermDaysOfGrace":30}
                ],"pageInfo":{"hasNextPage":false}}}}
                """ : request.Query.Contains("skip: 0", StringComparison.Ordinal) ? """
                {"data":{"ordersWithOffsetPaging":{"items":[
                    {"id":1,"orderNumber":"R-1","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-01-10",
                    "statePrinted":1,"stateCanceled":1,"linkCarriedOnTo":7,"currency":978,"sumGrossTotal":95.20,"sumTaxTotal":15.20,
                    "successor":{"id":7,"orderType":"STORNO","customerNumber":"00042","currency":978,"stateAccounted":1,"linkCarriedOnFrom":1}},
                    {"id":2,"orderNumber":"R-2","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-10",
                    "stateAccounted":1,"currency":978,"sumGrossTotal":357,"sumTaxTotal":57},
                    {"id":3,"orderNumber":"A-1","orderType":"AUFTRAGSBESTAETIGUNG","customerNumber":"00042","entryDate":"2026-01-01",
                    "currency":978,"sumGrossTotal":119,"sumTaxTotal":19},
                    {"id":4,"orderNumber":"X-1","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-02-10",
                    "statePrinted":1,"stateCanceled":1,"currency":978,"sumGrossTotal":95.20,"sumTaxTotal":15.20}
                ],"pageInfo":{"hasNextPage":true}}}}
                """ : """
                {"data":{"ordersWithOffsetPaging":{"items":[
                    {"id":5,"orderNumber":"G-2","orderType":"GUTSCHRIFT","customerNumber":"00042","entryDate":"2026-03-15",
                    "statePrinted":1,"currency":978,"sumGrossTotal":59.50,"sumTaxTotal":9.50},
                    {"id":6,"orderNumber":"G-Entwurf","orderType":"GUTSCHRIFT","customerNumber":"00042","entryDate":"2026-03-11",
                    "statePrinted":0,"currency":978,"sumGrossTotal":59.50,"sumTaxTotal":9.50},
                    {"id":7,"orderNumber":"S-1","orderType":"STORNO","customerNumber":"00042","entryDate":"2026-03-15",
                    "stateAccounted":1,"linkCarriedOnFrom":1,"currency":978,"sumGrossTotal":-95.20,"sumTaxTotal":-15.20,
                    "predecessor":{"id":1,"orderType":"RECHNUNG","customerNumber":"00042","currency":978,
                        "statePrinted":1,"stateCanceled":1,"linkCarriedOnTo":7}},
                    {"id":8,"orderNumber":"USD","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-31",
                    "stateAccounted":1,"currency":840,"sumGrossTotal":50}
                ],"pageInfo":{"hasNextPage":false}}}}
                """)));
        await using var provider = Build(handler);
        var source = (IPartyRevenueTrendSource)provider.GetRequiredService<IBusinessDirectory>();
        var party = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "7"), PartyKind.Customer, "1");
        var result = await source.ReadRevenueTrendAsync(party, new(2026, 1, 1), new(2026, 4, 1), default);
        Assert.IsTrue(result.HasOpenBalances);
        var eurSales = result.Documents.Where(row => row.Series == PartyRevenueSeries.Sales && row.CurrencyNumber == 978).ToArray();
        CollectionAssert.AreEquivalent(new[] { "R-1", "R-2", "G-2", "S-1" }, eurSales.Select(row => row.Number).ToArray());
        Assert.AreEqual(80m, eurSales.Single(row => row.Number == "R-1").NetAmount);
        Assert.AreEqual(-80m, eurSales.Single(row => row.Number == "S-1").NetAmount);
        Assert.AreEqual(250m, eurSales.Sum(row => row.NetAmount));
        Assert.AreEqual(297.50m, eurSales.Sum(row => row.GrossAmount));
        Assert.AreEqual(100m, result.Documents.Single(row => row.Series == PartyRevenueSeries.Orders).NetAmount);
        var open = result.Documents.Single(row => row.Series == PartyRevenueSeries.OpenBalances);
        Assert.AreEqual("R-2", open.Number);
        Assert.AreEqual(197.50m, open.GrossAmount);
        Assert.IsNull(open.NetAmount);
        Assert.IsNull(result.Documents.Single(row => row.CurrencyNumber == 840).NetAmount);
        Assert.IsTrue(handler.Requests.Where(request => request.Query.Contains("PartyRevenueTrend", StringComparison.Ordinal))
            .All(request => request.Headers["CompanyId"] == "7"
                && request.Query.Contains("gte: \"2026-01-01T00:00:00.0000000\", lt: \"2026-04-01T00:00:00.0000000\"", StringComparison.Ordinal)));
        Assert.IsTrue(handler.Requests.Any(request => request.Query.Contains("skip: 4", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task PaymentBehaviorRequiresPaidFlagKnownDateAndKnownDueDate()
    {
        var handler = new ScriptedHandler((request, _) => Task.FromResult(Json(IsLogin(request)
            ? """{"data":{"token":"opaque-token"}}"""
            : request.Query.Contains("party:", StringComparison.Ordinal) ? "{\"data\":{\"party\":" + PartyCustomer + "}}"
            : request.Query.Contains("skip: 0", StringComparison.Ordinal) ? """
                {"data":{"ordersWithOffsetPaging":{"items":[
                    {"id":1,"orderNumber":"P-1","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-10",
                    "statePayed":1,"statePrinted":0,"stateAccounted":0,"paymentDate":"2026-03-17","currency":978,
                    "sumGrossTotal":119,"sumPartPaymentReceivable":119,"paymentTermDaysOfGrace":10},
                    {"id":2,"orderNumber":"P-2","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-10",
                    "statePayed":1,"paymentDate":"2026-03-20","paymentTermDaysOfGrace":10},
                    {"id":3,"orderNumber":"P-3","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-10",
                    "statePayed":1,"paymentDate":"2026-03-25","fixedDueDate":1,"paymentTermDaysOfGrace":10},
                    {"id":4,"orderNumber":"P-4","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-10",
                    "statePayed":1,"paymentDate":"2027-01-01","paymentTermDaysOfGrace":10}
                ],"pageInfo":{"hasNextPage":true}}}}
                """ : """
                {"data":{"ordersWithOffsetPaging":{"items":[
                    {"id":5,"orderNumber":"T-1","orderType":"SAMMELRECHNUNG","customerNumber":"00042","entryDate":"2026-03-10",
                    "statePrinted":1,"statePayed":0,"paymentDate":"2026-03-25","sumPartPaymentReceived":20,
                    "sumPartPaymentReceivable":99,"paymentTermDaysOfGrace":10},
                    {"id":6,"orderNumber":"O-1","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-10",
                    "statePrinted":1,"statePayed":0,"paymentTermDaysOfGrace":10},
                    {"id":7,"orderNumber":"X-1","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-10",
                    "statePayed":1,"stateCanceled":1,"paymentDate":"2026-03-25","paymentTermDaysOfGrace":10},
                    {"id":8,"orderNumber":"P-5","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-10",
                    "statePayed":1,"paymentDate":null,"paymentTermDaysOfGrace":10}
                ],"pageInfo":{"hasNextPage":false}}}}
                """)));
        await using var provider = Build(handler);
        var source = (IPartyPaymentBehaviorSource)provider.GetRequiredService<IBusinessDirectory>();
        var party = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "7"), PartyKind.Customer, "1");
        var result = await source.ReadPaymentBehaviorAsync(party, new(2026, 4, 10), default);
        Assert.IsTrue(result.IsComplete);
        Assert.HasCount(7, result.Items);
        var rows = result.Items.ToDictionary(row => row.Number);
        Assert.AreEqual(-3, rows["P-1"].DeviationDays);
        Assert.AreEqual(0, rows["P-2"].DeviationDays);
        Assert.IsNull(rows["P-3"].DeviationDays);
        Assert.IsNull(rows["P-4"].PaidOn);
        Assert.IsNull(rows["P-5"].PaidOn);
        Assert.AreEqual(PartyPaymentState.PartiallyPaid, rows["T-1"].State);
        Assert.IsNull(rows["T-1"].PaidOn);
        Assert.AreEqual(PartyPaymentState.Open, rows["O-1"].State);
        Assert.IsFalse(rows.ContainsKey("X-1"));
        var requests = handler.Requests.Where(request => request.Query.Contains("query PartyPaymentBehavior", StringComparison.Ordinal)).ToArray();
        Assert.HasCount(2, requests);
        StringAssert.Contains(requests[1].Query, "skip: 4");
        Assert.IsTrue(requests.All(request => request.Headers["CompanyId"] == "7"
            && request.Query.Contains("customerNumber: { eq: \"00042\" }", StringComparison.Ordinal)
            && !request.Query.Contains("statePayed: { eq:", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task OpenItemsKeepApiRemaindersAndExcludeSettledCanceledAndDraftDocuments()
    {
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.Contains("party:", StringComparison.Ordinal))
                return Task.FromResult(Json("{\"data\":{\"party\":" + PartyCustomer + "}}"));
            if (request.Query.Contains("PartyOpenItemTerms", StringComparison.Ordinal))
                return Task.FromResult(Json("""{"data":{"paymentTerms":[{"name":"Netto 14 Tage","daysOfGrace":14,"fixedDueDate":0}]}}"""));
            var first = request.Query.Contains("skip: 0", StringComparison.Ordinal);
            return Task.FromResult(Json(first ? """
                {"data":{"ordersWithOffsetPaging":{"items":[
                    {"id":1,"orderNumber":"R-103","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-10",
                    "statePrinted":1,"currency":978,"sumPartPaymentReceivable":197.50,"sumPartPaymentReceived":100,"paymentTermDaysOfGrace":30},
                    {"id":2,"orderNumber":"R-104","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-25",
                    "stateAccounted":1,"statePayed":1,"currency":978,"sumPartPaymentReceivable":59.50},
                    {"id":3,"orderNumber":"R-105","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-25",
                    "stateAccounted":1,"stateCanceled":1,"currency":978,"sumPartPaymentReceivable":119},
                    {"id":4,"orderNumber":"R-106","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-25",
                    "statePrinted":0,"stateAccounted":0,"currency":978,"sumPartPaymentReceivable":119},
                    {"id":5,"orderNumber":"R-107","orderType":"RECHNUNG","customerNumber":"00042","entryDate":"2026-03-25",
                    "statePrinted":1,"currency":978,"sumPartPaymentReceivable":0}
                ],"pageInfo":{"hasNextPage":true}}}}
                """ : """
                {"data":{"ordersWithOffsetPaging":{"items":[
                    {"id":6,"orderNumber":"R-108","orderType":"ABSCHLAGSRECHNUNG","customerNumber":"00042","entryDate":"2026-03-25",
                    "stateAccounted":1,"currency":840,"sumPartPaymentReceivable":119,"paymentTermName":"",
                    "customer":{"number":"00042","paymentTermName":"Netto 14 Tage"}},
                    {"id":7,"orderNumber":"R-109","orderType":"SCHLUSSRECHNUNG","customerNumber":"00042","entryDate":"2026-03-25",
                    "stateAccounted":1,"currency":978,"sumGrossTotal":499,"fixedDueDate":1}
                ],"pageInfo":{"hasNextPage":false}}}}
                """));
        });
        await using var provider = Build(handler);
        var source = (IPartyOpenItemSource)provider.GetRequiredService<IBusinessDirectory>();
        var party = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "7"), PartyKind.Customer, "1");
        var result = await source.ReadOpenItemsAsync(party, new(2026, 4, 10), default);
        Assert.IsFalse(result.IsComplete);
        CollectionAssert.AreEqual(new[] { "R-103", "R-108", "R-109" }, result.Items.Select(item => item.Number).ToArray());
        var correctedRemainder = result.Items[0];
        Assert.AreEqual(197.50m, correctedRemainder.RemainingAmount);
        Assert.AreEqual(PartyReceivableState.PartiallyPaid, correctedRemainder.State);
        Assert.AreEqual(new DateOnly(2026, 4, 9), correctedRemainder.DueDate);
        Assert.IsTrue(correctedRemainder.IsDueDateCalculated);
        Assert.AreEqual(new DateOnly(2026, 4, 8), result.Items[1].DueDate);
        Assert.AreEqual(840, result.Items[1].CurrencyNumber);
        Assert.IsNull(result.Items[2].RemainingAmount);
        Assert.IsNull(result.Items[2].DueDate);
        var requests = handler.Requests.Where(request => request.Query.Contains("query PartyOpenItems", StringComparison.Ordinal)).ToArray();
        Assert.HasCount(2, requests);
        StringAssert.Contains(requests[1].Query, "skip: 5");
        Assert.IsTrue(requests.All(request => request.Headers["CompanyId"] == "7"
            && request.Query.Contains("customerNumber: { eq: \"00042\" }", StringComparison.Ordinal)
            && request.Query.Contains("2026-04-10T23:59:59", StringComparison.Ordinal)
            && !request.Query.Contains("GUTSCHRIFT", StringComparison.Ordinal)
            && !request.Query.Contains("STORNO", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task ArticleRevenueKeepsSignedCorrectionsBalancesAndCurrencies()
    {
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.Contains("party:", StringComparison.Ordinal))
                return Task.FromResult(Json("{\"data\":{\"party\":" + PartyCustomer + "}}"));
            var first = request.Query.Contains("skip: 0", StringComparison.Ordinal);
            var documents = first
                ? new[]
                {
                    Document(1, "RECHNUNG", 978, 100, 119, balance: 1),
                    Document(2, "GUTSCHRIFT", 978, 25, 29.75m),
                    Document(3, "RECHNUNG", 978, 400, 476, printed: 0),
                    Document(4, "RECHNUNG", 978, 70, 83.30m)
                }
                : new[]
                {
                    Document(5, "STORNO", 978, -70, -83.30m, originalType: 3),
                    Document(6, "SAMMELRECHNUNG", 840, 220, null),
                    Document(7, "GUTSCHRIFT", 978, -10, -11.9m),
                    Document(8, "STORNO", 978, 10, 11.9m, originalType: 4),
                    Document(9, "RECHNUNG", 978, -10, -11.9m, articleId: 5),
                    Document(10, "RECHNUNG", 978, 2, 2, lineType: "TEXT")
                };
            return Task.FromResult(Json(System.Text.Json.JsonSerializer.Serialize(new
            {
                data = new { ordersWithOffsetPaging = new { items = documents, pageInfo = new { hasNextPage = first } } }
            })));
        });
        await using var provider = Build(handler);
        var source = (IPartyArticleRevenueSource)provider.GetRequiredService<IBusinessDirectory>();
        var party = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "7"), PartyKind.Customer, "1");
        var result = await source.ReadArticleRevenueAsync(party, new(2026, 11, 1), new(2026, 12, 1), default);
        Assert.IsTrue(result.IsComplete);
        var euro = result.Items.Single(row => row.CurrencyNumber == 978 && row.ArticleNumber == "ART-4");
        Assert.AreEqual(25m, euro.NetAmount);
        Assert.AreEqual(29.75m, euro.GrossAmount);
        Assert.AreEqual(25m / 15m * 100, euro.SharePercent);
        Assert.HasCount(6, euro.Documents);
        Assert.AreEqual(0m, euro.Documents.Where(doc => doc.Number is "B-4" or "B-5").Sum(doc => doc.NetAmount));
        Assert.AreEqual(-25m, euro.Documents.Single(doc => doc.Number == "B-2").NetAmount);
        Assert.AreEqual(10m, euro.Documents.Single(doc => doc.Number == "B-8").NetAmount);
        Assert.AreEqual(-10m, result.Items.Single(row => row.ArticleNumber == "ART-5").NetAmount);
        var dollar = result.Items.Single(row => row.CurrencyNumber == 840);
        Assert.AreEqual(220m, dollar.NetAmount);
        Assert.IsNull(dollar.GrossAmount);
        Assert.AreEqual(100m, dollar.SharePercent);
        var requests = handler.Requests.Where(request => request.Query.Contains("query PartyArticleRevenue", StringComparison.Ordinal)).ToArray();
        Assert.HasCount(2, requests);
        StringAssert.Contains(requests[1].Query, "skip: 4");
        Assert.IsTrue(requests.All(request => request.Headers["CompanyId"] == "7"
            && request.Query.Contains("customerNumber: { eq: \"00042\" }", StringComparison.Ordinal)
            && request.Query.Contains("entryDate: { gte: \"2026-11-01T00:00:00.0000000\", lt: \"2026-12-01T00:00:00.0000000\" }",
                StringComparison.Ordinal)
            && !request.Query.Contains("AUFTRAGSBESTAETIGUNG", StringComparison.Ordinal)));

        static object Document(int id, string type, int currency, decimal net, decimal? gross, int balance = 0,
            int printed = 1, int? originalType = null, int articleId = 4, string lineType = "STAMM") => new
        {
            id, orderNumber = $"B-{id}", customerNumber = "00042", entryDate = "2026-11-06T12:00:00", orderType = type,
            currency, sumGrossTotal = gross, statePrinted = printed, stateCanceled = id == 4 ? 1 : 0, stateCanceledOrgType = originalType,
            positions = new[] { new { itemId = articleId, itemNumber = $"ART-{articleId}", orderLineType = lineType, quantity = 2,
                balanceQuantityInvoiced = balance, sumNetAfterDiscount = net, sumGrossAfterDiscount = gross } }
        };
    }

    [TestMethod]
    public async Task PurchaseReadKeepsSupplierScopeAndSeparatesPurchaseKinds()
    {
        var handler = new ScriptedHandler((request, _) => Task.FromResult(IsLogin(request)
            ? Json("""{"data":{"token":"opaque-token"}}""")
            : request.Query.Contains("party:", StringComparison.Ordinal) ? Json("{\"data\":{\"party\":" + PartySupplier + "}}")
            : Json("""
                {"data":{"ordersWithOffsetPaging":{"items":[
                    {"id":1,"orderNumber":"B-1","orderType":"BESTELLUNG","supplierNumber":"00042","entryDate":"2026-11-06","projectNumber":"P-1"},
                    {"id":2,"orderNumber":"W-1","orderType":"WARENEINGANG","supplierNumber":"00042","entryDate":"2026-11-06"},
                    {"id":3,"orderNumber":"R-1","orderType":"EINGANGSRECHNUNG","supplierNumber":"00042","entryDate":"2026-11-06"},
                    {"id":4,"orderNumber":"S-1","orderType":"BESTELLUNG","supplierNumber":"00042","entryDate":"2026-11-06","stateCanceled":1}
                ],"pageInfo":{"hasNextPage":false}}}}
                """)));
        await using var provider = Build(handler);
        var source = (IPartyPurchaseSource)provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "7");
        var customer = await source.ReadPurchasesAsync(new(company, PartyKind.Customer, "1"), new(2026, 11, 6), new(2026, 12, 1), default);
        Assert.IsEmpty(customer.Items);
        StringAssert.Contains(customer.Message!, "keine eindeutige Zuordnung");
        Assert.IsEmpty(handler.Requests);
        var supplier = await source.ReadPurchasesAsync(new(company, PartyKind.Supplier, "1"), new(2026, 11, 6), new(2026, 12, 1), default);
        CollectionAssert.AreEqual(new[] { PartyPurchaseKind.Order, PartyPurchaseKind.GoodsReceipt, PartyPurchaseKind.Invoice },
            supplier.Items.Select(item => item.Kind).ToArray());
        Assert.AreEqual("P-1", supplier.Items[0].ProjectReference);
        var request = handler.Requests.Last();
        Assert.AreEqual("7", request.Headers["CompanyId"]);
        StringAssert.Contains(request.Query, "supplierNumber: { eq: \"00042\" }");
        StringAssert.Contains(request.Query, "[BESTELLUNG, WARENEINGANG, EINGANGSRECHNUNG]");
    }

    [TestMethod]
    public async Task ProjectsResolveExactCustomersAndOnlyUnambiguousSupplierReferences()
    {
        var noReferences = false;
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.Contains("party:", StringComparison.Ordinal))
                return Task.FromResult(Json("{\"data\":{\"party\":" +
                    (request.Query.Contains("supplier(", StringComparison.Ordinal) ? PartySupplier : PartyCustomer) + "}}"));
            if (request.Query.Contains("ordersWithOffsetPaging", StringComparison.Ordinal))
                return Task.FromResult(Json(noReferences ? """{"data":{"ordersWithOffsetPaging":{"items":[],"pageInfo":{"hasNextPage":false}}}}"""
                    : """
                    {"data":{"ordersWithOffsetPaging":{"items":[
                        {"id":5,"supplierNumber":"00042","entryDate":"2026-11-06","orderType":"BESTELLUNG","projectNumber":"P-LINK"},
                        {"id":6,"supplierNumber":"00042","entryDate":"2026-11-06","orderType":"WARENEINGANG","projectNumber":"P-DUP"},
                        {"id":7,"supplierNumber":"00042","entryDate":"2026-11-06","orderType":"BESTELLUNG","projectNumber":"P-STALE"},
                        {"id":8,"supplierNumber":"00042","entryDate":"2026-11-06","orderType":"BESTELLUNG","projectNumber":"P-LINK"}
                    ],"pageInfo":{"hasNextPage":false}}}}
                    """));
            return Task.FromResult(Json(request.Query.Contains("customerNumber: { eq:", StringComparison.Ordinal)
                ? """{"data":{"projects":[{"id":11,"projectNumber":"P-C","projectName":"Kundenprojekt","description":"Montage vor Ort","customerNumber":"00042","completed":1}]}}"""
                : """
                    {"data":{"projects":[
                        {"id":12,"projectNumber":"P-LINK","projectName":"Lieferantenprojekt","customerNumber":"other","completed":0},
                        {"id":13,"projectNumber":"P-DUP","projectName":"Mehrdeutig"},
                        {"id":14,"projectNumber":"P-DUP","projectName":"Mehrdeutig"}
                    ]}}
                    """));
        });
        await using var provider = Build(handler);
        var source = (IPartyProjectSource)provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "7");
        var today = new DateOnly(2026, 12, 1);
        var customer = await source.ReadProjectsAsync(new(company, PartyKind.Customer, "1"), today, default);
        Assert.AreEqual("P-C", customer.Items.Single().Number);
        Assert.AreEqual(true, customer.Items.Single().Completed);
        Assert.AreEqual("Montage vor Ort", customer.Items.Single().Description);
        var supplier = await source.ReadProjectsAsync(new(company, PartyKind.Supplier, "1"), today, default);
        Assert.AreEqual("P-LINK", supplier.Items.Single().Number);
        Assert.AreEqual(false, supplier.Items.Single().Completed);
        StringAssert.Contains(supplier.Message!, "mehrdeutig");
        var requests = handler.Requests.Where(request => request.Query.Contains("projects(where:", StringComparison.Ordinal)).ToArray();
        Assert.HasCount(2, requests);
        Assert.IsTrue(requests.All(request => request.Headers["CompanyId"] == "7"));
        StringAssert.Contains(requests[0].Query, "customerNumber: { eq: \"00042\" }");
        StringAssert.Contains(requests[1].Query, "projectNumber: { in:");
        noReferences = true;
        var none = await source.ReadProjectsAsync(new(company, PartyKind.Supplier, "1"), today, default);
        Assert.IsEmpty(none.Items);
        StringAssert.Contains(none.Message!, "keine Projektzuordnung");
        Assert.HasCount(2, handler.Requests.Where(request => request.Query.Contains("projects(where:", StringComparison.Ordinal)).ToArray());
    }

    [TestMethod]
    public async Task SubscriptionTemplatesFilterByPartyAndDistinguishOlderApisFromEmptyLists()
    {
        var response = """
            {"data":{"subscriptionTemplates":[{"id":11,"orderNumber":"ABO-1","customerNumber":"00042",
                "customer":{"id":1},"subscriptionBegin":"2026-01-01","subscriptionClosed":0,"sumGrossTotal":119,"currency":978,
                "positions":[{"orderLinePositionNumber":"1","itemNumber":"A-1","itemName":"Wartung","quantity":2,"sumNetAfterDiscount":100}]}]}}
            """;
        var handler = new ScriptedHandler((request, _) =>
        {
            if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
            if (request.Query.Contains("party:", StringComparison.Ordinal))
                return Task.FromResult(Json("{\"data\":{\"party\":" +
                    (request.Query.Contains("supplier(", StringComparison.Ordinal) ? PartySupplier : PartyCustomer) + "}}"));
            return Task.FromResult(Json(response));
        });
        await using var provider = Build(handler);
        var source = (IPartySubscriptionTemplateSource)provider.GetRequiredService<IBusinessDirectory>();
        var company = new CompanyKey(LexwareProductLine.Pro, "isolated-installation", "7");
        var customer = new PartyKey(company, PartyKind.Customer, "1");
        var result = await source.ReadSubscriptionTemplatesAsync(customer, default);
        Assert.IsTrue(result.IsComplete, result.Message);
        var template = result.Items.Single();
        Assert.AreEqual("ABO-1", template.Number);
        Assert.AreEqual(new DateOnly(2026, 1, 1), template.StartsOn);
        Assert.AreEqual(119m, template.GrossTotal);
        Assert.AreEqual("A-1", template.Positions.Single().ArticleNumber);
        StringAssert.Contains(handler.Requests.Last().Query, "customerNumber: { eq: \"00042\" }");
        Assert.AreEqual("7", handler.Requests.Last().Headers["CompanyId"]);

        var supplier = new PartyKey(new(LexwareProductLine.Pro, "isolated-installation", "8"), PartyKind.Supplier, "1");
        response = response.Replace("customer", "supplier", StringComparison.Ordinal);
        Assert.HasCount(1, (await source.ReadSubscriptionTemplatesAsync(supplier, default)).Items);
        StringAssert.Contains(handler.Requests.Last().Query, "supplierNumber: { eq: \"00042\" }");
        Assert.AreEqual("8", handler.Requests.Last().Headers["CompanyId"]);
        response = response.Replace("\"supplier\":{\"id\":1}", "\"supplier\":{\"id\":2}", StringComparison.Ordinal);
        var foreign = await source.ReadSubscriptionTemplatesAsync(supplier, default);
        Assert.IsFalse(foreign.IsComplete);
        Assert.IsEmpty(foreign.Items);

        response = """{"data":{"subscriptionTemplates":[]}}""";
        var empty = await source.ReadSubscriptionTemplatesAsync(customer, default);
        Assert.IsTrue(empty.IsComplete);
        Assert.IsEmpty(empty.Items);
        response = """{"errors":[{"message":"The field subscriptionTemplates does not exist on the type Query."}]}""";
        var unsupported = await source.ReadSubscriptionTemplatesAsync(customer, default);
        Assert.IsFalse(unsupported.IsComplete);
        StringAssert.Contains(unsupported.Message!, "ab 5.00");
    }

    private static ScriptedHandler AddressHandler(string record) => new((request, _) => Task.FromResult(IsLogin(request)
        ? Json("""{"data":{"token":"opaque-token"}}""")
        : Json(request.Query.Contains("party:", StringComparison.Ordinal) ? "{\"data\":{\"party\":" + record + "}}" : "{\"data\":{\"parties\":[" + record + "]}}")));

    private static ScriptedHandler PartyHandler() => new((request, _) =>
    {
        if (IsLogin(request)) return Task.FromResult(Json("""{"data":{"token":"opaque-token"}}"""));
        var supplier = request.Query.Contains("supplier", StringComparison.Ordinal);
        if (request.Query.Contains("party:", StringComparison.Ordinal))
            return Task.FromResult(Json("{\"data\":{\"party\":" + (request.Query.Contains("id: 99", StringComparison.Ordinal) ? "null" : supplier ? PartySupplier : PartyCustomer) + "}}"));
        return Task.FromResult(Json("{\"data\":{\"parties\":[" + (supplier ? PartySupplier : PartyCustomer) + "]}}"));
    });

    private static ServiceProvider Build(ScriptedHandler handler, string? store = null, MutableClock? clock = null, ProConnectionOptions? options = null)
    {
        var services = new ServiceCollection();
        new ProPluginServices().ConfigureServices(services);
        services.AddSingleton(options ?? Credentials);
        services.AddSingleton<TimeProvider>(clock ?? new MutableClock());
        services.AddSingleton<IProRegistry>(new FakeRegistry(new(store is null ? null : Path.GetDirectoryName(store), null, null)));
        services.AddSingleton<IProHttpHandlerFactory>(new HandlerFactory(handler));
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private string CreateStore() { var path = Path.Combine(_root, "PropertyStore"); Directory.CreateDirectory(path); return path; }
    private static void WriteCompany(string store, string id, string name) => File.WriteAllText(Path.Combine(store, "Company" + id + ".ps"),
        "<ps xmlns:ps=\"urn:haufe-lexware-de:ps\"><Company><ps:data><value>" + System.Security.SecurityElement.Escape(JsonSerializer.Serialize(new { name })) + "</value></ps:data></Company></ps>");
    private static bool IsLogin(CapturedRequest request) => request.Query.Contains("token(", StringComparison.Ordinal);
    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private static ScriptedHandler DefaultHandler(string body) => new((request, _) => Task.FromResult(IsLogin(request) ? Json("""{"data":{"token":"opaque-token"}}""") : Json(body)));

    private sealed class FakeRegistry(ProRegistryPaths paths) : IProRegistry { public ProRegistryPaths ReadPaths() => paths; }
    private sealed class HandlerFactory(ScriptedHandler handler) : IProHttpHandlerFactory { public HttpMessageHandler Create() => handler; }
    private sealed class MutableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 5, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed record CapturedRequest(string Query, Dictionary<string, string> Headers);
    private sealed class ScriptedHandler(Func<CapturedRequest, CancellationToken, Task<HttpResponseMessage>> script) : HttpMessageHandler
    {
        private int _active;
        public ConcurrentQueue<CapturedRequest> Requests { get; } = new();
        public int MaximumConcurrent { get; private set; }
        public bool Disposed { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var active = Interlocked.Increment(ref _active); MaximumConcurrent = Math.Max(active, MaximumConcurrent);
            try
            {
                using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                var captured = new CapturedRequest(document.RootElement.GetProperty("query").GetString()!, request.Headers.ToDictionary(header => header.Key, header => string.Join(",", header.Value), StringComparer.OrdinalIgnoreCase));
                Requests.Enqueue(captured);
                return await script(captured, cancellationToken);
            }
            finally { Interlocked.Decrement(ref _active); }
        }
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
    }
}
