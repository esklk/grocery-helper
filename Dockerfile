FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY GroceryHelper.sln .
COPY src/GroceryHelper/GroceryHelper.csproj src/GroceryHelper/
COPY tests/GroceryHelper.Tests/GroceryHelper.Tests.csproj tests/GroceryHelper.Tests/
RUN dotnet restore
COPY . .
ARG VERSION=0.0.0
RUN dotnet publish src/GroceryHelper/GroceryHelper.csproj -c Release -o /app --no-restore -p:Version=${VERSION}

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true \
    Database__Path=/data/grocery.db
VOLUME /data
ENTRYPOINT ["dotnet", "GroceryHelper.dll"]
