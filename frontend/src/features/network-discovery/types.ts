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
  hostName: string | null;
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

export interface DeviceEvidence {
  key: string;
  source: string;
  kind: string;
  value: string | null;
  observedAt: string;
  port?: number | null;
}

export interface DeviceFingerprint {
  address: string;
  interfaceId: string | null;
  state: string;
  confidence: string;
  manufacturer: string | null;
  manufacturerHint: string | null;
  model: string | null;
  serialNumber: string | null;
  firmwareVersion: string | null;
  macAddress: string | null;
  detectedProtocols: string[];
  evidence: DeviceEvidence[];
  capabilities: string[];
  authenticationRequirement: string | null;
  suggestedAction: string | null;
  identifiedAt: string;
  stage: string;
}

export interface AuthenticateRequest {
  address: string;
  interfaceId: string;
  protocol: string;
  port?: number | null;
  username?: string | null;
  password?: string | null;
  communicationKey?: string | null;
}

export interface AuthenticationOutcome {
  succeeded: boolean;
  attendanceCapable: boolean;
  accessEventsCapable: boolean;
  errorCode: string | null;
  errorMessage: string | null;
  protocol: string | null;
  authenticationRequirement: string | null;
  metadata: {
    manufacturer: string | null;
    model: string | null;
    serialNumber: string | null;
    firmwareVersion: string | null;
    macAddress: string | null;
  } | null;
}

export interface IdentifyRequest {
  address: string;
  interfaceId: string;
  observedOpenPorts: number[];
  macAddress?: string | null;
}
