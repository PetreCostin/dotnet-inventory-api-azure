FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json InventoryApi.slnx ./
COPY src/InventoryApi/InventoryApi.csproj src/InventoryApi/
RUN dotnet restore src/InventoryApi/InventoryApi.csproj
COPY src ./src
RUN dotnet publish src/InventoryApi -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080 \
    ConnectionStrings__Inventory="Data Source=/data/inventory.db"
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "InventoryApi.dll"]
