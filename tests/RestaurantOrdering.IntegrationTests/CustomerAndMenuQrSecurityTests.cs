using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using RestaurantOrdering.Application.Features.Customers.DTOs;
using RestaurantOrdering.Application.Features.QrCodes.DTOs;
using RestaurantOrdering.IntegrationTests.Infrastructure;
using Xunit;

namespace RestaurantOrdering.IntegrationTests;

public sealed class CustomerAndMenuQrSecurityTests : IClassFixture<TestWebApplicationFactory>
{
    private static readonly object Customer = new { Name = "Test Customer", Phone = "+966500000001" };
    private static readonly object MenuQr = new { TargetUrl = "https://localhost/menu/restaurant-b", IsActive = true };
    private readonly TestWebApplicationFactory _factory;

    public CustomerAndMenuQrSecurityTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("invalid-token", HttpStatusCode.Unauthorized)]
    [InlineData(TestDataSeeder.ManagerAEmail, HttpStatusCode.Forbidden)]
    [InlineData(TestDataSeeder.OwnerBEmail, HttpStatusCode.NotFound)]
    public async Task AdminOperations_RejectUnauthorizedAccess(string? credential, HttpStatusCode expected)
    {
        await TestDataSeeder.SeedAsync(_factory.Services);
        using var owner = await CreateAuthenticatedClientAsync(TestDataSeeder.OwnerAEmail);
        var customers = AdminUrl(TestDataSeeder.RestaurantAId, "customers");
        var qrCodes = AdminUrl(TestDataSeeder.RestaurantAId, "menu-qr-codes");
        var customer = await ReadAsync<CustomerDto>(await owner.PostAsJsonAsync(customers, Customer), HttpStatusCode.Created);
        var qr = await ReadAsync<QrCodeDto>(await owner.PostAsJsonAsync(qrCodes, MenuQr), HttpStatusCode.Created);

        using var client = CreateClient();
        if (credential == "invalid-token")
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        }
        else if (credential is not null)
        {
            await AuthenticateAsync(client, credential);
        }

        await AssertDeniedOperationsAsync(client, customers, customer.Id, Customer, expected, HttpMethod.Delete, "");
        await AssertDeniedOperationsAsync(client, qrCodes, qr.Id, MenuQr, expected, HttpMethod.Post, "/deactivate");
    }

    [Fact]
    public async Task Owner_CanManageCustomersAndMenuQrCodes()
    {
        await TestDataSeeder.SeedAsync(_factory.Services);
        using var owner = await CreateAuthenticatedClientAsync(TestDataSeeder.OwnerBEmail);
        var customers = AdminUrl(TestDataSeeder.RestaurantBId, "customers");
        var qrCodes = AdminUrl(TestDataSeeder.RestaurantBId, "menu-qr-codes");
        var customer = await ReadAsync<CustomerDto>(await owner.PostAsJsonAsync(customers, Customer), HttpStatusCode.Created);
        var qr = await ReadAsync<QrCodeDto>(await owner.PostAsJsonAsync(qrCodes, MenuQr), HttpStatusCode.Created);
        Assert.Equal(TestDataSeeder.RestaurantBId, customer.RestaurantId);
        Assert.Equal(TestDataSeeder.RestaurantBId, qr.RestaurantId);

        Assert.Contains(await ReadAsync<CustomerDto[]>(await owner.GetAsync(customers), HttpStatusCode.OK), item => item.Id == customer.Id);
        Assert.Contains(await ReadAsync<QrCodeDto[]>(await owner.GetAsync(qrCodes), HttpStatusCode.OK), item => item.Id == qr.Id);

        var customerUrl = $"{customers}/{customer.Id}";
        var qrUrl = $"{qrCodes}/{qr.Id}";
        Assert.Equal(customer.Id, (await ReadAsync<CustomerDto>(await owner.GetAsync(customerUrl), HttpStatusCode.OK)).Id);
        Assert.Equal(qr.Id, (await ReadAsync<QrCodeDto>(await owner.GetAsync(qrUrl), HttpStatusCode.OK)).Id);

        var updatedCustomer = await ReadAsync<CustomerDto>(
            await owner.PutAsJsonAsync(customerUrl, new { Name = "Updated Customer", customer.Phone }), HttpStatusCode.OK);
        Assert.Equal("Updated Customer", updatedCustomer.Name);
        const string menuUrl = "https://localhost/api/v1/public/restaurants/restaurant-b/menu";
        var updatedQr = await ReadAsync<QrCodeDto>(
            await owner.PutAsJsonAsync(qrUrl, new { TargetUrl = menuUrl, IsActive = true }), HttpStatusCode.OK);
        Assert.Equal(menuUrl, updatedQr.TargetUrl);
        Assert.True(updatedQr.IsActive);
        using var anonymous = CreateClient();
        await AssertStatusAsync(anonymous.GetAsync(updatedQr.TargetUrl), HttpStatusCode.OK);

        await AssertStatusAsync(owner.DeleteAsync(customerUrl), HttpStatusCode.NoContent);
        await AssertStatusAsync(owner.GetAsync(customerUrl), HttpStatusCode.NotFound);
        var deactivatedQr = await ReadAsync<QrCodeDto>(await owner.PostAsync($"{qrUrl}/deactivate", null), HttpStatusCode.OK);
        Assert.False(deactivatedQr.IsActive);
    }

    [Fact]
    public async Task Owner_CannotReadOrModifyForeignResourceIdsUnderOwnRestaurantRoute()
    {
        await TestDataSeeder.SeedAsync(_factory.Services);
        using var ownerA = await CreateAuthenticatedClientAsync(TestDataSeeder.OwnerAEmail);
        using var ownerB = await CreateAuthenticatedClientAsync(TestDataSeeder.OwnerBEmail);
        var customersB = AdminUrl(TestDataSeeder.RestaurantBId, "customers");
        var qrCodesB = AdminUrl(TestDataSeeder.RestaurantBId, "menu-qr-codes");
        var customer = await ReadAsync<CustomerDto>(await ownerB.PostAsJsonAsync(customersB, Customer), HttpStatusCode.Created);
        var qr = await ReadAsync<QrCodeDto>(await ownerB.PostAsJsonAsync(qrCodesB, MenuQr), HttpStatusCode.Created);
        var foreignCustomer = $"{AdminUrl(TestDataSeeder.RestaurantAId, "customers")}/{customer.Id}";
        var foreignQr = $"{AdminUrl(TestDataSeeder.RestaurantAId, "menu-qr-codes")}/{qr.Id}";

        await AssertStatusAsync(ownerA.GetAsync(foreignCustomer), HttpStatusCode.NotFound);
        await AssertStatusAsync(ownerA.PutAsJsonAsync(foreignCustomer, Customer), HttpStatusCode.NotFound);
        await AssertStatusAsync(ownerA.DeleteAsync(foreignCustomer), HttpStatusCode.NotFound);
        await AssertStatusAsync(ownerA.GetAsync(foreignQr), HttpStatusCode.NotFound);
        await AssertStatusAsync(ownerA.PutAsJsonAsync(foreignQr, MenuQr), HttpStatusCode.NotFound);
        await AssertStatusAsync(ownerA.PostAsync($"{foreignQr}/deactivate", null), HttpStatusCode.NotFound);

        Assert.Equal(customer.Name, (await ReadAsync<CustomerDto>(
            await ownerB.GetAsync($"{customersB}/{customer.Id}"), HttpStatusCode.OK)).Name);
        Assert.True((await ReadAsync<QrCodeDto>(await ownerB.GetAsync($"{qrCodesB}/{qr.Id}"), HttpStatusCode.OK)).IsActive);
    }

    private static async Task AssertDeniedOperationsAsync(
        HttpClient client, string collectionUrl, Guid id, object payload, HttpStatusCode expected,
        HttpMethod finalMethod, string finalSuffix)
    {
        var itemUrl = $"{collectionUrl}/{id}";
        await AssertStatusAsync(client.GetAsync(collectionUrl), expected);
        await AssertStatusAsync(client.GetAsync(itemUrl), expected);
        await AssertStatusAsync(client.PostAsJsonAsync(collectionUrl, payload), expected);
        await AssertStatusAsync(client.PutAsJsonAsync(itemUrl, payload), expected);
        using var request = new HttpRequestMessage(finalMethod, itemUrl + finalSuffix);
        await AssertStatusAsync(client.SendAsync(request), expected);
    }

    private static async Task AssertStatusAsync(Task<HttpResponseMessage> pending, HttpStatusCode expected)
    {
        using var response = await pending;
        Assert.Equal(expected, response.StatusCode);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected)
    {
        using (response)
        {
            Assert.Equal(expected, response.StatusCode);
            return Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>());
        }
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string email)
    {
        var client = CreateClient();
        await AuthenticateAsync(client, email);
        return client;
    }

    private static async Task AuthenticateAsync(HttpClient client, string email)
    {
        var login = await ReadAsync<JsonElement>(
            await client.PostAsJsonAsync("/api/v1/auth/login", new { Email = email, Password = TestDataSeeder.CorrectPassword }),
            HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
    }

    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    private static string AdminUrl(Guid restaurantId, string resource) => $"/api/v1/admin/restaurants/{restaurantId}/{resource}";
}
