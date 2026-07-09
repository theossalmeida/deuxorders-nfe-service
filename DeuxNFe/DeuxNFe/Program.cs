using DeuxNFe.Services;
using DeuxNFe.DTOs;
using Polly;
using Polly.Retry;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

var resiliencePolicy = Policy.Handle<Exception>().WaitAndRetryAsync(3, i => TimeSpan.FromSeconds(Math.Pow(2, i)));

builder.Services.AddSingleton<AsyncRetryPolicy>(resiliencePolicy);

builder.Services.AddScoped<ZeusFiscalService>();

var app = builder.Build();

app.MapPost("/api/v1/emitir-nfce", async (
    [FromBody] PedidoNfceDTO pedido,
    AsyncRetryPolicy policy, 
    ZeusFiscalService zeusService) =>
{
    try
    {
        var resultado = await policy.ExecuteAsync(() => zeusService.EmitirAsync(pedido));
        return Results.Ok(resultado);
    }
    catch (Exception ex)
    {
        return Results.Json(new { Mensagem = "SEFAZ indisponível", Detalhe = ex.Message }, statusCode: 503);
    }
});

app.Run();