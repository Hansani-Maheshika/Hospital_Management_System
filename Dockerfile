FROM mcr.microsoft.com/dotnet/sdk:10.0.404 AS build
WORKDIR /src
COPY global.json NuGet.Config ./
COPY HospitalManagementSystem/HospitalManagementSystem.csproj HospitalManagementSystem/packages.lock.json ./HospitalManagementSystem/
RUN dotnet restore HospitalManagementSystem/HospitalManagementSystem.csproj --configfile NuGet.Config --locked-mode
COPY HospitalManagementSystem/ ./HospitalManagementSystem/
RUN dotnet publish HospitalManagementSystem/HospitalManagementSystem.csproj -c Release --no-restore -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish ./
ENV ASPNETCORE_HTTP_PORTS=10000
EXPOSE 10000
USER app
ENTRYPOINT ["dotnet", "HospitalManagementSystem.dll"]
