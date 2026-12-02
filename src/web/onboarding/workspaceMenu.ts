import type { WorkspaceAccess, WorkspacePanel } from './OfficerWorkspace'
import { canReadDeveloperInventory, isDeveloperStaff } from './developerRoles'

type Permission = 'canManageMembers' | 'canManageUnits' | 'canManageTurnover' | 'canReadSettings' | 'canReadAudit' | 'canApproveSettings' | 'canReadOpeningBalances' | 'canReadBillingRates' | 'canReadUnitStatements' | 'canReadDeveloperHandover'
type MenuTool = { label: string; panel?: WorkspacePanel; permission?: Permission | 'canPostOfficePayments' | 'canReviewChargeDisputes' | 'canManagePaymentPlans' | 'canReadExpenses' | 'canReadBudgets' | 'canReadFinanceReports' | 'canReadTransparency' | 'canReadCompliance' | 'canReadAnnouncements' | 'canManageVisitorPasses' | 'canOperateGate' | 'canSubmitMaintenance' | 'canReviewMaintenance' | 'canReadVendors' }

const tools = {
  overview: { label: 'Dashboard', panel: 'overview' },
  units: { label: 'Units and members', panel: 'units', permission: 'canManageUnits' },
  collections: { label: 'Collections', panel: 'collections', permission: 'canPostOfficePayments' },
  billing: { label: 'Billing', panel: 'billing', permission: 'canReadBillingRates' },
  openingBalances: { label: 'Opening balances', panel: 'opening-balances', permission: 'canReadOpeningBalances' },
  approvals: { label: 'Approvals', panel: 'approvals', permission: 'canApproveSettings' },
  disputes: { label: 'Disputes', panel: 'disputes', permission: 'canReviewChargeDisputes' },
  plans: { label: 'Payment plans', panel: 'payment-plans', permission: 'canManagePaymentPlans' },
  expenses: { label: 'Expenses', panel: 'expenses', permission: 'canReadExpenses' },
  budget: { label: 'Budget vs actual', panel: 'budget', permission: 'canReadBudgets' },
  reports: { label: 'Reports', panel: 'reports', permission: 'canReadFinanceReports' },
  transparency: { label: 'Transparency page', panel: 'transparency', permission: 'canReadTransparency' },
  compliance: { label: 'Compliance calendar', panel: 'compliance', permission: 'canReadCompliance' },
  announcements: { label: 'Announcements', panel: 'announcements', permission: 'canReadAnnouncements' },
  maintenance: { label: 'Maintenance', panel: 'maintenance', permission: 'canReviewMaintenance' },
  vendors: { label: 'Vendors', panel: 'vendors', permission: 'canReadVendors' },
  settings: { label: 'Settings', panel: 'settings', permission: 'canReadSettings' },
  audit: { label: 'Audit log', panel: 'audit', permission: 'canReadAudit' },
  privacy: { label: 'Privacy requests', panel: 'privacy' },
  portfolio: { label: 'All associations', panel: 'portfolio' },
  developerProjects: { label: 'All projects', panel: 'developer-projects' },
  manageProjects: { label: 'Manage projects', panel: 'manage-projects' },
  projectTeam: { label: 'Team and access', panel: 'team-and-access' },
  projectOverview: { label: 'Project overview', panel: 'project-overview' },
  projectReadiness: { label: 'Turnover readiness', panel: 'project-readiness' },
  unsoldUnits: { label: 'Unsold units', panel: 'project-inventory' },
  handoverPackage: { label: 'Handover package', panel: 'project-handover', permission: 'canReadDeveloperHandover' },
  home: { label: 'Home', panel: 'resident-home' },
  statement: { label: 'Statement', panel: 'statement', permission: 'canReadUnitStatements' },
  visitors: { label: 'Visitors', panel: 'visitors', permission: 'canManageVisitorPasses' },
  requests: { label: 'Requests', panel: 'maintenance-self', permission: 'canSubmitMaintenance' },
  profile: { label: 'Profile', panel: 'profile' },
  gate: { label: 'Main gate', panel: 'gate', permission: 'canOperateGate' },
  invitations: { label: 'Invitations', panel: 'invitations', permission: 'canManageMembers' },
  members: { label: 'Members', panel: 'members', permission: 'canManageMembers' },
  turnover: { label: 'Officer turnover', panel: 'turnover', permission: 'canManageTurnover' },
} as const satisfies Record<string, MenuTool>

type Tool = keyof typeof tools
type Group = readonly [label: string, options: readonly Tool[]]
type WorkspaceMenuGroup = { group: string; label: string; items: (MenuTool & { id: Tool })[] }
const projectOperations = ['overview', 'units', 'collections', 'expenses', 'reports'] as const
const projectTools = ['projectOverview', 'projectReadiness', 'unsoldUnits', 'handoverPackage'] as const

export function isProjectOperation(panel?: string): panel is typeof projectOperations[number] {
  return projectOperations.some(operation => operation === panel)
}

export function canUseProjectTools(access: WorkspaceAccess) {
  return access.hasDeveloperProject === true &&
    access.roles.some(role => role === 'DeveloperRepresentative' || isDeveloperStaff(role))
}

export function canOpenProjectOperation(access: WorkspaceAccess, panel?: WorkspacePanel) {
  if (!canUseProjectTools(access) || !isProjectOperation(panel)) return false
  if (panel === 'overview') {
    return access.canReadFinanceDashboard || access.canReadSettings || access.canReadCompliance ||
      access.canManageTurnover || access.canPostOfficePayments
  }
  return access[tools[panel].permission]
}
export const portfolioMenu: WorkspaceMenuGroup[] = [
  { group: 'Portfolio', label: 'Portfolio', items: [{ id: 'portfolio', ...tools.portfolio }] },
]
const developerTools = ['developerProjects', 'manageProjects', 'projectTeam'] as const
export const developerMenu = (canManageTeam: boolean): WorkspaceMenuGroup[] => [
  { group: 'Developer', label: 'Developer', items: (canManageTeam ? developerTools : ['developerProjects'] as const)
    .map(id => ({ id, ...tools[id] })) },
]
const treasurer: readonly Group[] = [
  ['Overview', ['overview', 'units', 'collections', 'billing', 'openingBalances']],
  ['Money', ['disputes', 'plans', 'expenses', 'budget']],
  ['Reports', ['reports', 'transparency', 'compliance']],
  ['Community', ['announcements', 'maintenance', 'vendors']],
  ['Trust', ['settings', 'audit', 'privacy']],
]
const board: readonly Group[] = [
  ['Overview', ['overview', 'approvals']],
  ['Money', ['disputes', 'expenses', 'budget']],
  ['Reports', ['reports', 'transparency', 'compliance']],
  ['Community', ['announcements']],
  ['Trust', ['settings', 'audit']],
]
const resident: readonly Group[] = [['Resident', ['home', 'statement', 'transparency', 'announcements', 'visitors', 'requests', 'privacy', 'profile']]]
const defaults: readonly Group[] = [['Overview', ['overview', 'units']]]
const developerStaffMenu: readonly Group[] = [
  ['Developer', ['developerProjects']], ['Selected project', projectTools],
]
const roleMenus: Partial<Record<string, readonly Group[]>> = {
  AssociationAdmin: [...treasurer, ...board],
  Treasurer: treasurer,
  BoardMember: board,
  AuditCommittee: [['Audit', ['reports', 'audit', 'budget', 'transparency']]],
  PropertyManager: [['Portfolio', ['portfolio']], ['Managed association', ['overview', 'units', 'collections', 'maintenance', 'vendors', 'compliance', 'announcements']]],
  BuildingAdministrator: [['Community', ['maintenance', 'vendors']]],
  AdminStaff: [['Community', ['maintenance', 'vendors']]],
  DeveloperRepresentative: [['Developer', developerTools],
    ['Selected project', projectTools],
    ['Overview', ['overview', 'units']]],
  Owner: resident,
  Resident: resident,
  AuthorizedRepresentative: resident,
  Guard: [['Gate', ['gate']]],
}

export function getWorkspaceMenu(access: WorkspaceAccess, allowPortfolio: boolean): WorkspaceMenuGroup[] {
  const roleGroups = access.roles.flatMap(role => roleMenus[role] ?? (isDeveloperStaff(role) ? developerStaffMenu : []))
  const groups = new Map<string, (MenuTool & { id: Tool })[]>()
  const seen = new Set<Tool>()

  function add(group: string, ids: readonly Tool[], liveOnly = false) {
    for (const id of ids) {
      const tool: MenuTool = tools[id]
      if (seen.has(id)) continue
      if (id === 'portfolio' && !allowPortfolio) continue
      if (group === 'Developer' && !allowPortfolio) continue
      if (group === 'Selected project' && !access.hasDeveloperProject) continue
      if (id === 'unsoldUnits' && !access.roles.some(canReadDeveloperInventory)) continue
      if (id === 'privacy' && !access.canSubmitPrivacyRequests && !access.canReviewPrivacyRequests) continue
      if ((id === 'profile' || id === 'home') && !access.canSubmitPrivacyRequests) continue
      if (tool.permission && !access[tool.permission]) {
        if (!liveOnly && (id === 'collections' || (id === 'units' && access.roles.includes('Treasurer')) ||
          (id === 'maintenance' && access.roles.includes('Treasurer')) || (id === 'statement' && group === 'Resident'))) {
          addEntry(group, id, { label: tool.label })
        }
        continue
      }
      addEntry(group, id, tool)
    }
  }

  function addEntry(group: string, id: Tool, tool: MenuTool) {
    const groupItems = groups.get(group) ?? []
    groupItems.push({ ...tool, id })
    groups.set(group, groupItems)
    seen.add(id)
  }

  if (canUseProjectTools(access)) {
    add('Developer', access.roles.includes('DeveloperRepresentative') ? developerTools : ['developerProjects'])
    add('Selected project', projectTools, true)
    add('Selected project', projectOperations.filter(panel => canOpenProjectOperation(access, panel)), true)
  }
  for (const [group, ids] of roleGroups.length ? roleGroups : defaults) add(group, ids)
  add('Selected project', ['unsoldUnits', 'handoverPackage'])
  add('Overview', ['units'], true)
  add('Overview', ['openingBalances'], true)
  add('Overview', ['billing'], true)
  add('Overview', ['statement'], true)
  add('Money', ['plans'], true)
  add('Trust', ['settings', 'audit'], true)
  add('Administration', ['invitations', 'members', 'turnover'], true)
  return [...groups].map(([group, items]) => ({
    group, label: group === 'Managed association' || group === 'Selected project' ? access.name : group, items,
  }))
}
