export const developerStaffRoles = {
  DeveloperProjectManager: 'Head of property management',
  DeveloperTurnoverOfficer: 'Turnover officer',
  DeveloperAccounting: 'Accounting',
  DeveloperCustomerCare: 'Customer care',
} as const

export const isDeveloperStaff = (role: string): role is keyof typeof developerStaffRoles =>
  Object.hasOwn(developerStaffRoles, role)

export const canReadDeveloperInventory = (role: string) =>
  ['DeveloperRepresentative', 'DeveloperProjectManager', 'DeveloperAccounting', 'Treasurer', 'PropertyManager'].includes(role)

export const developerRoleLabel = (role: string) =>
  isDeveloperStaff(role) ? developerStaffRoles[role] : 'Developer representative'
