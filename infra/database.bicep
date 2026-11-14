// Banco mcpmaster no Postgres Flexible Server compartilhado (resource group database-shared-rg). O servidor é do
// Cutout e só é referenciado (existing): este arquivo não declara nem altera servidor, SKU, firewall, backup ou outros
// bancos. Aplicado pelo infra/bootstrap.ps1 (deployment mcpmaster-database), com conta Owner; o CD não tem acesso a
// este resource group.

@description('Nome do servidor compartilhado (saída serverName do deployment shared-database).')
param serverName string

param databaseName string = 'mcpmaster'

resource server 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' existing = {
  name: serverName
}

resource database 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2024-08-01' = {
  parent: server
  name: databaseName
  properties: {
    charset: 'UTF8'
    collation: 'en_US.utf8'
  }
}

output databaseName string = database.name
