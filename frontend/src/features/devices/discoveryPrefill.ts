// Discovery port hints are not manufacturer verification. The manual form opens disabled.
export function discoveryPrefill(params: URLSearchParams) {
  const hint = params.get('protocol')?.toLowerCase() ?? '';
  const hintedZkteco = hint === 'zkteco-tcp' || hint === 'zkteco';
  const rawPort = Number(params.get('port'));
  const port = hintedZkteco ? (Number.isInteger(rawPort) && rawPort > 0 && rawPort <= 65535 ? rawPort : 4370)
    : Number.isInteger(rawPort) && rawPort > 0 && rawPort <= 65535 ? rawPort : 80;
  const zkteco = hintedZkteco || (hint === 'tcp' && port === 4370);
  const dahua = hint === 'dahua-tcp' || hint === 'dahua-cgi';
  return {
    ipAddress: params.get('ip') ?? '', port,
    brand: zkteco ? 'zkteco' : dahua ? 'dahua' : 'hikvision',
    protocol: zkteco ? 'tcp' : hint === 'https' ? 'https' : 'http',
    isEnabled: false,
  };
}
