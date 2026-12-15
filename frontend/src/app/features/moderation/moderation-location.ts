import { Injectable } from '@angular/core';
import { ParamMap } from '@angular/router';
import { CASE_STATES, CONTENT_TYPES, PRIORITIES, SOURCES } from './moderation-labels';

export interface QueueFilters {
  page: number;
  status: string;
  priority: string;
  contentType: string;
  source: string;
  appealsOnly: string;
}

export function readQueueFilters(params?: ParamMap): QueueFilters {
  const option = (name: string, values: Record<string, string>) => {
    const value = params?.get(name) ?? '';
    return Object.hasOwn(values, value) ? value : '';
  };
  const page = Number(params?.get('page'));
  const appealsOnly = params?.get('appealsOnly') === 'true' ? 'true' : '';
  return {
    page: Number.isSafeInteger(page) && page >= 1 ? page : 1,
    status: appealsOnly ? '' : option('status', CASE_STATES),
    priority: option('priority', PRIORITIES),
    contentType: option('contentType', CONTENT_TYPES),
    source: option('source', SOURCES),
    appealsOnly,
  };
}

export function queueParams(filters: QueueFilters) {
  const { page, status, priority, contentType, source, appealsOnly } = filters;
  return {
    page: page > 1 ? page : null,
    status: status || null,
    priority: priority || null,
    contentType: contentType || null,
    source: source || null,
    appealsOnly: appealsOnly || null,
  };
}

@Injectable({ providedIn: 'root' })
export class ModerationReturn {
  last: { id: string; row: number } | undefined;
}
