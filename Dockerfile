FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Arena.csproj Program.cs NuGet.Config ./
RUN dotnet publish Arena.csproj -c Release -o /out --no-self-contained
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
ENV PORT=10000
USER app
ENTRYPOINT ["dotnet", "Arena.dll"]
