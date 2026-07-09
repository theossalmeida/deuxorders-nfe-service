using DeuxNFe.Services;
using DeuxNFe.DTOs;
using Polly;
using Polly.Retry;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

var resiliencePolicy = Policy.Handle<Exception>().WaitAndRetryAsync(3, i => TimeSpan.FromSeconds(Math.Pow(2, i)));

builder.Services.AddSingleton<AsyncRetryPolicy>(resiliencePolicy);
builder.Services.AddScoped<ZeusFiscalService>();
builder.Services.AddHttpClient();

var app = builder.Build();

app.MapPost("/api/v1/emitir-nfce", async (
    [FromBody] PedidoNfceDTO pedido,
    AsyncRetryPolicy policy,
    ZeusFiscalService zeusService,
    IHttpClientFactory httpFactory,
    IConfiguration config) =>
{
    NfceResultadoDTO resultado;
    try
    {
        resultado = await policy.ExecuteAsync(() => zeusService.EmitirAsync(pedido));
    }
    catch (Exception ex)
    {
        return Results.Json(new { Mensagem = "Falha ao emitir NFC-e", Detalhe = ex.Message }, statusCode: 503);
    }

    _ = Task.Run(async () =>
    {
        var url = config["BackendCallbackUrl"];
        if (string.IsNullOrEmpty(url)) return;
        try
        {
            var client = httpFactory.CreateClient();
            await client.PostAsJsonAsync(url, new
            {
                orderId     = pedido.PedidoId,
                dataEmitida = DateTime.UtcNow,
                valor       = pedido.ValorTotal,
                nfe         = resultado.PdfBase64,
                xml         = resultado.Xml,
                qrCodeUrl   = resultado.QrCodeUrl
            });
        }
        catch { }
    });

    return Results.Ok(resultado);
});

app.Run();
