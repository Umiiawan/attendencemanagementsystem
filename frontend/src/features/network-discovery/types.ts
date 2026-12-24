export interface NetworkInterfaceInfo {
  id: string;
  name: string;
  description: string;
  status: string;
  isEthernet: boolean;
  isWifi: boolean;
  isActive: boolean;
  ipv4Addresses: string[];
  ipv4SubnetMasks: string[];
  ipv4PrefixLengths: number[];
  gateways: string[];
}

export interface NetworkCandidate {
  address: string;
  port: number | null;
  protocol: string | null;
  interface: NetworkInterfaceInfo;
  timestamp: string;
  type: string;
  unverifiedManufacturer: string | null;
  macAddress: string | null;
  observedOpenPorts: number[];
  evidenceSources: string[];
  protocolHints: string[];
  reachability: string;
  suggestedAction: string | null;
  subnet: string;
  firstObservedAt: string;
  lastObservedAt: string;
}

export interface DiscoveryScanStatus {
  state: string;
  progress: number;
  startedAt: string | null;
  completedAt: string | null;
}

export interface DiagnosisResult {
  status: string;
  message: string | null;
  technicalDetails: string | null;
  recommendation: {
    address: string;
    prefixLength: number;
    reason: string;
    conflictChecked: boolean;
    warning: string | null;
  } | null;
}

export interface DiscoverySettings {
  autoDiscoveryEnabled: boolean;
  scanOnStartup: boolean;
  scanOnNetworkChanges: boolean;
  periodicDiscoveryEnabled: boolean;
  periodicIntervalSeconds: number;
  authorizedInterfaceIds: string[];
  updatedAt: string;
  lastCompletedScanAt: string | null;
  lastScanState: string;
  lastScanResultCount: number;
}

export interface DiagnosisRequest {
  interfaceId: string;
  connectionType: string;
  deviceAddress?: string;
  devicePrefixLength?: number;
}
