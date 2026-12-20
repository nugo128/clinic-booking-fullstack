# syntax=docker/dockerfile:1
# Clinic API (.NET 10). Build context: ./api   →   docker build -t clinic-api ./api
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Clinic.slnx ./
COPY src/ src/
RUN dotnet publish src/Clinic.Api/Clinic.Api.csproj -c Release -o /out -p:TreatWarningsAsErrors=true

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /out ./
# Data file (JSON store) and token-encryption keys live on a volume owned by the non-root user the image provides.
RUN mkdir -p /app/data && chown -R $APP_UID /app/data
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080 \
    Store__DataFile=/app/data/clinic.json \
    DataProtection__KeysPath=/app/data/keys
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=3s --start-period=20s --retries=5 \
  CMD ["dotnet", "Clinic.Api.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "Clinic.Api.dll"]
