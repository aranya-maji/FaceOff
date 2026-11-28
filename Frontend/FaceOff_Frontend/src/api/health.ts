import type { HealthResponse } from './index';
import { apiRequest } from './client';

export async function fetchHealth(): Promise<HealthResponse> {
  return apiRequest<HealthResponse>('/api/health');
}
