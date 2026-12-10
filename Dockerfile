FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY SmartQueue.sln ./
COPY src/SmartQueue.Api/SmartQueue.Api.csproj src/SmartQueue.Api/
RUN dotnet restore src/SmartQueue.Api/SmartQueue.Api.csproj

COPY src/SmartQueue.Api/ src/SmartQueue.Api/
RUN dotnet publish src/SmartQueue.Api/SmartQueue.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish .
USER app
ENTRYPOINT ["dotnet", "SmartQueue.Api.dll"]
