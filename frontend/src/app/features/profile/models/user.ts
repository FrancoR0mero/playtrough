import { RelationshipDto } from '../../friends/models/friend';
import { PremiumTheme } from '../../../shared/components/premium-badge/premium-themes';

export type Visibility = 'public' | 'private';
export type ProfileRestriction = 'private' | 'friends_only';
export interface PrivacyDto {
  visibility: Visibility;
}

export interface UserSummaryDto {
  username: string;
  avatarUrl: string | null;
}

export interface UserSearchDto extends UserSummaryDto {
  relationship: RelationshipDto;
}

export interface UserSearchPage {
  items: UserSearchDto[];
  page: number;
  pageSize: number;
  hasMore: boolean;
}

export interface MyProfileDto extends UserSummaryDto {
  id: number;
  email: string;
  bio: string | null;
  hiddenByModeration?: boolean;
  premiumTheme?: PremiumTheme;
  createdAt: string;
  friendsCount: number;
  pendingReceivedCount: number;
  usernameChangeAvailableAt: string | null;
}

export interface ProfileDto extends UserSummaryDto {
  bio?: string | null;
  hiddenByModeration?: boolean;
  premiumTheme?: PremiumTheme;
  createdAt?: string | null;
  friendsCount?: number | null;
  relationship: RelationshipDto;
  isRestricted: boolean;
  restriction: ProfileRestriction | null;
}

export interface UpdateProfileRequest {
  username?: string;
  bio?: string | null;
  premiumTheme?: PremiumTheme;
}
